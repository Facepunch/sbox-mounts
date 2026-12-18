using System;
using Sandbox.Npcs;
using Sandbox.ModelEditor.Nodes;

namespace Source1.Tf2;

/// <summary>
/// Engineer teleporter: one component for both ends. Stand still on a ready entrance to come out at its exit, facing the way
/// the exit faces. The ends pair up by themselves, share their level and upgrade metal, and recharge together after each trip.
///
/// The host runs everything; the entrance drives its pair. Structure follows Dispenser.cs. Model, animation, sound and particle
/// names come from the TF2 files; recharge times and costs from the TF2 wiki; the short send and stand-still delays are tuned.
/// </summary>
[Title( "Engineer Teleporter" )]
[Category( "Team Fortress 2" )]
public sealed class Teleporter : Component, Component.IDamageable, Component.IPressable, IEngineerBuilding
{
	public enum BuildingState { Constructing, Upgrading, Idle, Ready, Sending, Recharging }

	Tf2BuildingData Data => IsExit ? Tf2BuildingData.TeleporterExit : Tf2BuildingData.TeleporterEntrance;
	float BuildSeconds => Data.Level( 1 ).BuildSeconds;
	float UpgradeSeconds => Data.Level( Level ).BuildSeconds; // Level has already gone up when the upgrade plays
	const float WrenchBoost = 1.5f; // added to the normal build speed, so 2.5x while boosted
	const float WrenchBoostSeconds = 1f;
	int UpgradeCost => Data.Level( Level ).UpgradeCost;
	const float SendSeconds = 0.35f; // from the flash at the entrance to arriving
	const float StandStillSeconds = 0.2f;
	const float SoundVolume = 0.55f; // same as the dispenser; 1 = TF2's own volume

	internal const float HalfWidth = 24;
	internal const float PadHeight = 12;
	const string BuildingModel = "models/buildables/teleporter.mdl";
	const string FinishedModel = "models/buildables/teleporter_light.mdl";

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool Blue { get; set; }
	[Property] public bool IsExit { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public int Level { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public BuildingState State { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int UpgradeMetal { get; private set; }
	/// <summary>The other end, once there is one.</summary>
	[Sync( SyncFlags.FromHost )] public Teleporter Match { get; private set; }

	/// <summary>Host only: who built this, so players' teleporters don't pair with each other's. Empty when spawned from the menu.</summary>
	internal Guid Builder { get; set; }

	public float MaxHealth => Data.MaxHealth( Level );
	float RechargeSeconds => Level switch { 1 => 10, 2 => 5, _ => 3 };
	bool Constructing => State == BuildingState.Constructing;
	public bool CanPickUp => Health > 0 && State is not (BuildingState.Constructing or BuildingState.Upgrading or BuildingState.Sending);
	bool Running => State is BuildingState.Ready or BuildingState.Sending or BuildingState.Recharging;
	string Team => Blue ? "blue" : "red";

	// Host
	TimeUntil _nextService, _assisted, _phase, _nextThink;
	PlayerController _waiting, _passenger;
	Vector3 _waitingAt;
	TimeSince _stoodStill;

	// Every client
	readonly AnimationPlayer _animation = new() { UseBlendGrids = true };
	Model _animatedModel;
	SourceModelSequenceData.Event[] _assemblyEvents = [];
	int _nextAssemblyEvent;
	bool _firstSample;
	float _spin;
	BuildingState _seenState;
	TimeSince _stateAge;
	int _shownLevel;
	bool _shownCharged, _shownBlur, _shownArrow;
	readonly List<GameObject> _runningEffects = [];
	GameObject _chargedEffect;
	SoundHandle _spinSound;
	int _spinSoundLevel;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var exit in new[] { false, true } )
			foreach ( var blue in new[] { false, true } )
				yield return new( "tf2", EntityKind.Building, $"teleporter_{(exit ? "exit" : "entrance")}{(blue ? "_blu" : "")}",
					$"Teleporter {(exit ? "Exit" : "Entrance")} ({(blue ? "BLU" : "RED")})", FinishedModel, "running" )
				{
					ModelPath = BuildingModel,
					Build = p =>
					{
						p.Root.NetworkMode = NetworkMode.Object;
						p.AddModel( p.Root, bones: true );
						var teleporter = p.Root.AddComponent<Teleporter>();
						teleporter.Blue = blue;
						teleporter.IsExit = exit;
						teleporter.Renderer = p.Renderer;
						var box = p.Root.AddComponent<BoxCollider>();
						box.Center = Vector3.Up * PadHeight * 0.5f;
						box.Scale = new Vector3( HalfWidth * 2, HalfWidth * 2, PadHeight );
					}
				};
	}

	// Same team rules as SentryGun.DispositionOf.
	internal Disposition DispositionOf( GameObject actor ) => Tf2Teams.DispositionOf( Blue, actor );

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || Health <= 0 || !float.IsFinite( damage.Damage ) || damage.Damage <= 0 ) return;
		if ( DispositionOf( damage.Attacker ) == Disposition.Friendly ) return;
		Health = Math.Max( 0, Health - damage.Damage );
		if ( Health <= 0 ) Demolish();
	}

	/// <summary>Blows it up, whether it was shot down or removed with the Destruction PDA. Host only.</summary>
	public void Demolish()
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		Health = 0;
		DestructionEffect( WorldPosition );
		foreach ( var piece in Renderer.Model?.GetData<ModelBreakPiece[]>() ?? [] )
		{
			var model = Model.Load( piece.Model );
			if ( !model.IsValid() || model.IsError ) continue;
			var go = new GameObject( false, "Teleporter debris" ) { WorldTransform = WorldTransform };
			go.Tags.Add( "debris" );
			var gib = go.AddComponent<Gib>();
			gib.Model = model;
			gib.MaterialGroup = Renderer.MaterialGroup;
			gib.FadeTime = 30;
			go.Enabled = true;
			if ( go.GetComponent<Rigidbody>() is { } body )
				body.Velocity = new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( 0.75f, 1.25f ) ).Normal * Game.Random.Float( 100, 450 );
			go.NetworkSpawn();
		}
		GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		// Blown up this frame: the parts it would update are already going.
		if ( GameObject.IsDestroyed ) return;
		if ( Networking.IsHost )
		{
			AdvanceConstruction();
			Think();
		}
		if ( _seenState != State )
		{
			_seenState = State;
			_stateAge = 0;
		}
		UpdateSpin();
		Animate();
	}

	// ---- Host: building, pairing and sending ----

	void AdvanceConstruction()
	{
		if ( !Constructing ) return;
		var step = Math.Min( 1 - Progress, Time.Delta * (_assisted > 0 ? 1 + WrenchBoost : 1) / BuildSeconds );
		Progress += step;
		Health = Math.Min( MaxHealth, Health + step * (MaxHealth - 1) );
		if ( Progress < 1 ) return;
		Health = MathF.Round( Health, 3 );
		State = BuildingState.Idle;
		PlaySound( "Building_Sentrygun.Built" );
	}

	void Think()
	{
		if ( Health <= 0 || Tf2Sapper.IsSapped( GameObject ) ) return;
		if ( State == BuildingState.Upgrading && _phase <= 0 ) State = BuildingState.Idle;

		if ( _nextThink <= 0 )
		{
			_nextThink = 0.1f;
			if ( !IsExit && !Match.IsValid() ) FindMatch();
		}
		if ( State is BuildingState.Constructing or BuildingState.Upgrading ) return;

		// A carried end is disabled: the pair waits until it's placed again.
		if ( !Match.IsValid() || !Match.GameObject.Active || Match.Health <= 0 || Match.State is BuildingState.Constructing or BuildingState.Upgrading )
		{
			State = BuildingState.Idle;
			_passenger = null;
			return;
		}
		if ( IsExit ) return; // the entrance runs the pair from here

		switch ( State )
		{
			case BuildingState.Idle:
				BecomeReady();
				break;
			case BuildingState.Ready:
				if ( FindPassenger() is { } player ) Send( player );
				break;
			case BuildingState.Sending:
				if ( _phase <= 0 ) Deliver();
				break;
			case BuildingState.Recharging:
				if ( _phase <= 0 ) BecomeReady();
				break;
		}
	}

	/// <summary>Pairs this entrance with the nearest free exit by the same builder. One spawned from the menu goes with anyone's.</summary>
	void FindMatch()
	{
		var exit = Scene.GetAllComponents<Teleporter>()
			.Where( x => x.IsExit && x.Blue == Blue && x.Health > 0 && !x.Match.IsValid()
				&& (x.Builder == Builder || x.Builder == Guid.Empty || Builder == Guid.Empty) )
			.OrderBy( x => x.Builder == Builder ? 0 : 1 ).ThenBy( x => x.WorldPosition.DistanceSquared( WorldPosition ) ).FirstOrDefault();
		if ( !exit.IsValid() ) return;
		Match = exit;
		exit.Match = this;

		// Replacing one end keeps the upgrades of the other.
		var best = exit.Level > Level || exit.Level == Level && exit.UpgradeMetal > UpgradeMetal ? exit : this;
		var other = best == this ? exit : this;
		if ( other.Level != best.Level )
		{
			other.Level = best.Level;
			if ( !other.Constructing ) other.Health = other.MaxHealth;
		}
		other.UpgradeMetal = best.UpgradeMetal;
	}

	void SetPairState( BuildingState state )
	{
		State = state;
		Match.State = state;
	}

	void BecomeReady()
	{
		_waiting = null;
		SetPairState( BuildingState.Ready );
		PlaySound( "Building_Teleporter.Ready" );
		Match.PlaySound( "Building_Teleporter.Ready" );
	}

	/// <summary>A friendly player who has stopped on the pad, as long as they can come out at the exit.</summary>
	PlayerController FindPassenger()
	{
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => x.IsValid() && OnPad( x )
			&& DispositionOf( x.GameObject ) == Disposition.Friendly && Npcs.HealthOf( x.GameObject ) is not { Health: <= 0 } );
		if ( player != _waiting || player.IsValid() && player.WorldPosition.Distance( _waitingAt ) > 0.5f )
		{
			_waiting = player;
			_waitingAt = player.IsValid() ? player.WorldPosition : default;
			_stoodStill = 0;
			return null;
		}
		return player.IsValid() && _stoodStill > StandStillSeconds && ArrivalIsClear( player, [], [] ) ? player : null;
	}

	bool OnPad( PlayerController player )
	{
		var local = WorldTransform.PointToLocal( player.WorldPosition );
		return MathF.Abs( local.x ) < HalfWidth && MathF.Abs( local.y ) < HalfWidth && local.z > PadHeight - 6 && local.z < PadHeight + 8;
	}

	Vector3 Arrival => Match.WorldPosition + Vector3.Up * (PadHeight + 1);

	SceneTrace Solid( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).WithoutTags( "trigger", "debris", MapClipRules.WeaponPickup );

	/// <summary>
	/// Whether the player can come out at the exit. Enemies in the way are collected in <paramref name="enemies"/> to be
	/// telefragged, and friends in <paramref name="friends"/> with a free spot beside the pad to nudge them to. Anything else in
	/// the way, such as a prop, or a friend with nowhere to go, blocks it.
	/// </summary>
	bool ArrivalIsClear( PlayerController player, List<GameObject> enemies, List<(GameObject Actor, Vector3 Spot)> friends )
	{
		var hull = new BBox( new Vector3( -15.5f, -15.5f, 0 ), new Vector3( 15.5f, 15.5f, 71 ) );
		var trace = Solid( Arrival, Arrival + Vector3.Up * 0.1f ).Size( hull ).IgnoreGameObjectHierarchy( player.GameObject );
		const int MostActors = 16;
		for ( var i = 0; i <= MostActors; i++ )
		{
			var check = trace.Run();
			if ( !check.Hit && !check.StartedSolid ) return true;
			if ( ActorOf( check.GameObject ) is not { } actor ) return false;
			if ( DispositionOf( actor ) == Disposition.Hostile ) enemies.Add( actor );
			else if ( NudgeSpot( actor, player, friends ) is { } spot ) friends.Add( (actor, spot) );
			else return false;
			trace = trace.IgnoreGameObjectHierarchy( actor );
		}
		return false;
	}

	/// <summary>The player or NPC an object is part of, or null.</summary>
	static GameObject ActorOf( GameObject hit )
	{
		if ( !hit.IsValid() ) return null;
		var actor = hit.GetComponentInParent<PlayerController>()?.GameObject ?? hit.GetComponentInParent<BaseNpc>()?.GameObject;
		return actor.IsValid() ? actor : null;
	}

	/// <summary>
	/// The nearest free place beside the arriving player for a friend to stand, or null. Tries the side they already lean
	/// towards first, then turns away from it both ways. Never through a wall or over a drop.
	/// </summary>
	Vector3? NudgeSpot( GameObject actor, PlayerController arriving, List<(GameObject Actor, Vector3 Spot)> taken )
	{
		const float Arriving = 16, Gap = 2, Drop = 40;
		var bounds = actor.GetBounds();
		var isPlayer = actor.GetComponent<PlayerController>().IsValid();
		var half = isPlayer ? 16 : (Math.Max( bounds.Size.x, bounds.Size.y ) * 0.5f).Clamp( 12, 48 );
		var height = isPlayer ? 72 : bounds.Size.z.Clamp( 24, 96 );
		var hull = new BBox( new Vector3( -half + 0.5f, -half + 0.5f, 0 ), new Vector3( half - 0.5f, half - 0.5f, height - 1 ) );

		var lean = (actor.WorldPosition - Arrival).WithZ( 0 );
		var firstYaw = lean.Length > 1 ? Rotation.LookAt( lean ).Yaw() : Match.WorldRotation.Yaw() + 90;
		foreach ( var turn in new[] { 0, 45, -45, 90, -90, 135, -135, 180 } )
		{
			var direction = Rotation.FromYaw( firstYaw + turn ).Forward;
			// The two hulls are upright boxes, so a diagonal has to go further to clear the corner.
			var distance = (Arriving + half + Gap) / Math.Max( MathF.Abs( direction.x ), MathF.Abs( direction.y ) );
			var spot = Arrival + direction * distance;
			if ( taken.Any( x => MathF.Abs( x.Spot.x - spot.x ) < half + Arriving && MathF.Abs( x.Spot.y - spot.y ) < half + Arriving ) ) continue;

			var wall = Solid( Arrival + Vector3.Up * 36, spot + Vector3.Up * 36 )
				.IgnoreGameObjectHierarchy( actor ).IgnoreGameObjectHierarchy( arriving.GameObject ).Run();
			if ( wall.Hit && ActorOf( wall.GameObject ) is null ) continue;

			var ground = Solid( spot, spot + Vector3.Down * Drop ).Size( hull )
				.IgnoreGameObjectHierarchy( actor ).IgnoreGameObjectHierarchy( arriving.GameObject ).Run();
			if ( !ground.Hit || ground.StartedSolid ) continue;
			return ground.EndPosition + Vector3.Up * 0.5f;
		}
		return null;
	}

	/// <summary>Kills an enemy standing where someone is about to arrive. The traveller gets the credit.</summary>
	static void Telefrag( GameObject enemy, PlayerController traveller )
	{
		if ( Npcs.HealthOf( enemy ) is not { Health: > 0 } health ) return;
		// TF2 deals 1000. Some mounted games' enemies have more health than that.
		var damage = new DamageInfo( health.Health + 1000, traveller.GameObject, traveller.GameObject )
		{
			Origin = enemy.WorldPosition + Vector3.Up * 72,
			Position = enemy.WorldPosition + Vector3.Up * 36
		};
		damage.Tags.Add( DamageTags.Crush );
		health.OnDamage( damage );
	}

	void Send( PlayerController player )
	{
		_passenger = player;
		_phase = SendSeconds;
		SetPairState( BuildingState.Sending );
		TeleportEffect( $"teleported_{Team}", "Building_Teleporter.Send" );
		Match.TeleportEffect( $"teleportedin_{Team}", "Building_Teleporter.Receive" );
	}

	void Deliver()
	{
		var player = _passenger;
		var enemies = new List<GameObject>();
		var friends = new List<(GameObject Actor, Vector3 Spot)>();
		_passenger = null;
		_waiting = null;
		var arrived = player.IsValid() && Npcs.HealthOf( player.GameObject ) is not { Health: <= 0 } && ArrivalIsClear( player, enemies, friends );
		if ( arrived )
		{
			foreach ( var enemy in enemies ) Telefrag( enemy, player );
			foreach ( var (friend, spot) in friends )
				TeleportTrigger.MoveActor( friend, spot, friend.WorldRotation, turn: false, stop: false );
			TeleportTrigger.MoveActor( player.GameObject, Arrival, Rotation.FromYaw( Match.WorldRotation.Yaw() ), turn: true, stop: true );
			ArrivalFlash( player.GameObject );
		}
		// As in TF2, only a teleport that happened uses up the charge. A blocked exit or a passenger who died leaves it Ready.
		if ( !arrived )
		{
			BecomeReady();
			return;
		}
		_phase = RechargeSeconds;
		SetPairState( BuildingState.Recharging );
	}

	// ---- Everyone: how it looks and sounds ----

	/// <summary>How fast the arms turn: up to speed when ready, down and back up over a recharge, winding down when unpaired.</summary>
	void UpdateSpin()
	{
		switch ( State )
		{
			case BuildingState.Ready or BuildingState.Sending:
				_spin = _spin.Approach( 1, 0.5f * Time.Delta );
				break;
			case BuildingState.Recharging:
				const float Slowest = 0.15f;
				var done = (_stateAge / RechargeSeconds).Clamp( 0, 1 );
				_spin = done < 0.4f ? MathX.Lerp( 1, Slowest, done / 0.4f ) : done < 0.6f ? Slowest : MathX.Lerp( Slowest, 1, (done - 0.6f) / 0.4f );
				break;
			default:
				_spin = Constructing ? 0 : _spin.Approach( 0, 0.25f * Time.Delta );
				break;
		}

		if ( Application.IsDedicatedServer ) return;
		if ( _spin <= 0.02f )
		{
			StopSpinSound();
			return;
		}
		if ( _spinSoundLevel != Level ) StopSpinSound();
		if ( !_spinSound.IsValid() && Sounds.Sound( $"Building_Teleporter.SpinLevel{Level}", "tf2" ) is { } sound )
		{
			_spinSound = Quieter( Sound.Play( sound, WorldPosition ) );
			_spinSoundLevel = Level;
		}
		if ( _spinSound.IsValid() ) _spinSound.Pitch = Math.Max( _spin, 0.1f );
	}

	void StopSpinSound()
	{
		if ( _spinSound.IsValid() ) _spinSound.Stop( 0.1f );
		_spinSound = null;
	}

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		var loader = Renderer.GetComponent<MountedModel>();
		if ( !loader.IsValid() ) return;
		var path = Constructing ? BuildingModel : FinishedModel;
		if ( loader.ModelPath != path )
		{
			_animation.Dispose();
			loader.ChangeModel( path );
		}
		var model = Renderer.Model;
		if ( !Renderer.Enabled || !model.IsValid() ) return;
		if ( _animatedModel != model )
		{
			_animatedModel = model;
			_nextAssemblyEvent = 0;
			_firstSample = true;
			_shownBlur = _shownArrow = false;
			_assemblyEvents = Constructing ? ModelSequences.Of( model ).Get( "build" )?.Events.OrderBy( e => e.Cycle ).ToArray() ?? [] : [];
			Renderer.MaterialGroup = model.GetMaterialGroupName( Blue ? 1 : 0 );
			_animation.Dispose();
			_animation.TimeControlledOverlay = "assembly";
			var layers = new Dictionary<string, IReadOnlyList<string>>();
			if ( Constructing ) layers["assembly"] = ["build"];
			_animation.OverlayLayers = layers;
		}

		var clip = Constructing ? "idle" : "running";
		if ( !_animation.Ensure( Renderer, [(clip, true)], clip ) ) return;
		if ( Constructing )
		{
			_animation.SampleOverlay( "build", Progress );
			while ( _nextAssemblyEvent < _assemblyEvents.Length && _assemblyEvents[_nextAssemblyEvent].Cycle <= Progress )
			{
				var evt = _assemblyEvents[_nextAssemblyEvent++];
				// Someone joining part way through only hears what comes next.
				if ( !_firstSample && !Application.IsDedicatedServer && Sounds.IsSoundEvent( evt ) && Sounds.Sound( evt.Options, "tf2" ) is { } sound )
					Quieter( GameObject.PlaySound( sound ) );
			}
			_firstSample = false;
		}
		else
		{
			_animation.Play( "running", _spin );
			ShowBodyGroup( "teleporter_blur", _spin >= 0.99f, ref _shownBlur );
			ShowBodyGroup( "teleporter_direction", !IsExit && Running, ref _shownArrow );
			if ( !IsExit && Match.IsValid() )
			{
				var toExit = Rotation.LookAt( (Match.WorldPosition - WorldPosition).WithZ( 0 ) ).Yaw() - WorldRotation.Yaw();
				// The arrow's pose parameter is mirrored and half a turn out.
				_animation.SetPoseParameter( "direction", Angles.NormalizeAngle( 180 - toExit ) );
			}
		}
		_animation.Tick();
		if ( !Application.IsDedicatedServer ) UpdateEffects();
	}

	void ShowBodyGroup( string group, bool show, ref bool shown )
	{
		if ( shown == show ) return;
		shown = show;
		Renderer.SetBodyGroup( group, show ? 1 : 0 );
	}

	void UpdateEffects()
	{
		var level = Running ? Level : 0;
		if ( level != _shownLevel )
		{
			_shownLevel = level;
			foreach ( var effect in _runningEffects ) StopEffect( effect );
			_runningEffects.Clear();
			StopEffect( _chargedEffect );
			_chargedEffect = null;
			_shownCharged = false;
			if ( level > 0 )
			{
				_runningEffects.Add( MountedEffects.Attach( $"teleporter_{Team}_{(IsExit ? "exit" : "entrance")}_level{level}", GameObject, "tf2" ) );
				foreach ( var arm in new[] { "arm_attach_L", "arm_attach_R" } )
					_runningEffects.Add( MountedEffects.Attach( $"teleporter_arms_circle_{Team}", Renderer.GetAttachmentObject( arm ), "tf2" ) );
			}
		}

		var charged = State == BuildingState.Ready;
		if ( charged == _shownCharged ) return;
		_shownCharged = charged;
		StopEffect( _chargedEffect );
		_chargedEffect = charged ? MountedEffects.Attach( $"teleporter_{Team}_charged_level{Level}", GameObject, "tf2" ) : null;
	}

	static void StopEffect( GameObject effect )
	{
		if ( effect.IsValid() ) ITemporaryEffect.DisableLoopingEffects( effect );
	}

	static SoundHandle Quieter( SoundHandle handle )
	{
		if ( handle.IsValid() ) handle.Volume *= SoundVolume;
		return handle;
	}

	// ---- Wrench service, the same as the sentry and dispenser ----

	string Status => State switch
	{
		BuildingState.Idle => IsExit ? "Needs an entrance" : "Needs an exit",
		BuildingState.Recharging => $"Recharging ({(_stateAge / RechargeSeconds).Clamp( 0, 1 ):P0})",
		_ => "Ready"
	};

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Blue != Tf2Teams.IsBlue( e.Source?.GetComponentInParent<PlayerController>() ) ? null : new IPressable.Tooltip(
		$"{(IsExit ? "Exit" : "Entrance")}: " + (Constructing ? $"Building ({Progress:P0})" : State == BuildingState.Upgrading ? $"Upgrading to level {Level}"
		: Health < MaxHealth ? $"Repair ({Health:0}/{MaxHealth})" : Level < Data.MaxLevel ? $"{Status}, upgrade level {Level} ({UpgradeMetal}/{UpgradeCost})" : $"{Status}, level {Level}")
		+ $"  |  You have {EngineerMetal.Get( e.Source.GameObject )} metal", "build", null );

	bool IPressable.CanPress( IPressable.Event e ) => false;
	// Looking at it shows its status, but only the wrench repairs, upgrades or refills it (see Wrench.Swing).
	bool IPressable.Press( IPressable.Event e ) => false;

	[Rpc.Host]
	public void RequestService( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Blue != Tf2Teams.IsBlue( player ) || _nextService > 0 || State is BuildingState.Upgrading or BuildingState.Sending ) return;
		if ( Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		if ( !EngineerMetal.HoldsWrench( player ) ) return;
		var point = WorldPosition + Vector3.Up * PadHeight * 0.5f;
		if ( player.EyeTransform.Position.Distance( point ) > 112 ) return; // lower than the other buildings, so a little further from the eye
		var trace = Scene.Trace.Ray( player.EyeTransform.Position, point ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit && !trace.GameObject.IsDescendant( GameObject ) && trace.GameObject != GameObject ) return;
		_nextService = 0.8f;
		var contact = trace.EndPosition;
		if ( Constructing )
		{
			ServiceEffect( contact, true, "nutsnbolts_build" );
			_assisted = WrenchBoostSeconds;
			return;
		}
		string particle = null;
		if ( Health < MaxHealth )
		{
			// TF2: 3 health per metal, up to 100 health per hit.
			var spent = EngineerMetal.Take( player.GameObject, (int)MathF.Ceiling( Math.Min( 100f, MaxHealth - Health ) / 3 ) );
			if ( spent > 0 )
			{
				Health = Math.Min( MaxHealth, Health + Math.Min( spent * 3f, 100f ) );
				particle = "nutsnbolts_repair";
			}
		}
		else if ( Level < Data.MaxLevel )
		{
			// TF2: each hit moves up to 25 metal from the player into the upgrade, which both ends share.
			var spent = EngineerMetal.Take( player.GameObject, Math.Min( 25, UpgradeCost - UpgradeMetal ) );
			if ( spent > 0 )
			{
				particle = "nutsnbolts_upgrade";
				UpgradeMetal += spent;
				if ( UpgradeMetal >= UpgradeCost )
				{
					Upgrade();
					if ( Match.IsValid() ) Match.Upgrade();
				}
				else if ( Match.IsValid() ) Match.UpgradeMetal = UpgradeMetal;
			}
		}
		ServiceEffect( contact, particle is not null, particle );
	}

	void Upgrade()
	{
		Level++;
		UpgradeMetal = 0;
		if ( Constructing ) return; // the other end finished its share while this one is still going up
		Health = MaxHealth;
		_phase = UpgradeSeconds;
		State = BuildingState.Upgrading;
		PlaySound( "Building_Sentrygun.Built" );
	}

	// ---- Effects sent from the host ----

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ServiceEffect( Vector3 contact, bool useful, string particle )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( particle is not null ) MountedEffects.Spawn( particle, new Transform( contact ), "tf2" );
		var name = useful ? "Weapon_Wrench.HitBuilding_Success" : "Weapon_Wrench.HitBuilding_Failure";
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, contact );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void DestructionEffect( Vector3 origin )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "ExplosionCore_buildings", new Transform( origin ), "tf2" );
		if ( Sounds.Sound( "Building_Teleporter.Explode", "tf2" ) is { } sound ) Quieter( Sound.Play( sound, origin ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void TeleportEffect( string particle, string name )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( particle, new Transform( WorldPosition ), "tf2" );
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) Quieter( Sound.Play( sound, WorldPosition ) );
	}

	/// <summary>The traveller's own short white flash.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ArrivalFlash( GameObject player )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || player.GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		ScreenFade.Show( Scene.Camera, Color.White.WithAlpha( 0.4f ), hold: 0.1f, fade: 0.4f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } sound ) Quieter( Sound.Play( sound, WorldPosition ) );
	}

	protected override void OnDestroy()
	{
		StopSpinSound();
		_animation.Dispose();
		base.OnDestroy();
	}
}

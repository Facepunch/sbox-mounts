using System;
using Sandbox.Npcs;
using Sandbox.ModelEditor.Nodes;

namespace Source1.Tf2;

[Title( "Engineer Sentry Gun" )]
[Category( "Team Fortress 2" )]
public sealed partial class SentryGun : Component, Component.IDamageable, Component.IPressable, IEngineerBuilding
{
	public enum BuildingState { Constructing, Upgrading, Searching, Attacking }

	static Tf2BuildingData Data => Tf2BuildingData.Sentry;
	static float BuildSeconds => Data.Level( 1 ).BuildSeconds;
	float UpgradeSeconds => Data.Level( Level ).BuildSeconds; // Level has already gone up when the upgrade plays
	const float WrenchBoost = 1.5f; // added to the normal build speed, so 2.5x while boosted
	const float WrenchBoostSeconds = 1f; // how long each hit's boost lasts; another hit restarts it
	int UpgradeCost => Data.Level( Level ).UpgradeCost;

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 1;
	public float MaxHealth => Data.MaxHealth( Level );
	public Vector3 EyePosition => WorldTransform.PointToWorld( Vector3.Up * (Level switch { 1 => 32, 2 => 40, _ => 46 }) );
	[Property] public bool Blue { get; set; }
	[Sync( SyncFlags.FromHost )] public int Level { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public BuildingState State { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int UpgradeMetal { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Shells { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Rockets { get; private set; }
	bool Building => State is BuildingState.Constructing or BuildingState.Upgrading;
	public bool CanPickUp => !Building && Health > 0;
	int ShellCapacity => Level == 1 ? 150 : 200;
	TimeUntil _nextService, _assisted;
	readonly AnimationPlayer _animation = new() { UseBlendGrids = true };
	Model _animatedModel;
	int _modelLevel, _damageStage;
	bool _assemblyModel;
	GameObject _smoke;
	SourceModelSequenceData.Event[] _assemblyEvents = [];
	int _nextAssemblyEvent;
	bool _firstSample;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var blue in new[] { false, true } )
			yield return new( "tf2", EntityKind.Building, blue ? "sentrygun_blu" : "sentrygun", $"Sentry Gun ({(blue ? "BLU" : "RED")})", "models/buildables/sentry1.mdl", "idle_off" )
			{
				ModelPath = "models/buildables/sentry1_heavy.mdl",
				Build = p =>
				{
					p.Root.NetworkMode = NetworkMode.Object;
					p.AddModel( p.Root, bones: true );
					var sentry = p.Root.AddComponent<SentryGun>();
					sentry.Blue = blue;
					sentry.Renderer = p.Renderer;
					var box = p.Root.AddComponent<BoxCollider>();
					box.Center = Vector3.Up * 33;
					box.Scale = new Vector3( 40, 40, 66 );
				}
			};
	}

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
		ShowDestruction( WorldPosition );
		foreach ( var piece in Renderer.Model?.GetData<ModelBreakPiece[]>() ?? [] )
		{
			var model = Model.Load( piece.Model );
			if ( !model.IsValid() || model.IsError ) continue;
			var go = new GameObject( false, "Sentry debris" ) { WorldTransform = WorldTransform };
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
		if ( Networking.IsHost ) Think();
		if ( Networking.IsHost && Building )
		{
			var duration = State == BuildingState.Upgrading ? UpgradeSeconds : BuildSeconds;
			var step = Math.Min( 1 - Progress, Time.Delta * (_assisted > 0 && State == BuildingState.Constructing ? 1 + WrenchBoost : 1) / duration );
			Progress += step;
			if ( State == BuildingState.Constructing ) Health = Math.Min( MaxHealth, Health + step * (MaxHealth - 1) );
			if ( Progress >= 1 )
			{
				if ( State == BuildingState.Constructing ) Health = MathF.Round( Health, 3 );
				State = BuildingState.Searching;
				Shells = ShellCapacity;
				if ( Level == 3 ) Rockets = 20;
				PlaySound( "Building_Sentrygun.Built" );
			}
		}
		if ( Networking.IsHost ) AdvanceAim();
		Animate();
	}

	void Animate()
	{
		if ( !Renderer.IsValid() ) return;
		if ( _modelLevel != Level || _assemblyModel != Building )
		{
			_modelLevel = Level;
			_assemblyModel = Building;
			_animation.Dispose();
			var loader = Renderer.GetComponent<MountedModel>();
			var path = $"models/buildables/sentry{Level}{(Building ? "_heavy" : "")}.mdl";
			if ( loader.ModelPath != path ) loader.ChangeModel( path );
		}
		var model = Renderer.Model;
		if ( !Renderer.Enabled || !model.IsValid() ) return;
		var clip = Level == 1 ? "build" : "upgrade";
		if ( _animatedModel != model )
		{
			_animatedModel = model;
			_damageStage = -1;
			_nextAssemblyEvent = 0;
			_firstSample = true;
			_assemblyEvents = Building ? ModelSequences.Of( model ).Get( clip )?.Events.OrderBy( e => e.Cycle ).ToArray() ?? [] : [];
			Renderer.MaterialGroup = model.GetMaterialGroupName( Blue ? 1 : 0 );
			_animation.Dispose();
			_animation.Gestures = ["fire", "fire_empty"];
			_animation.TimeControlledOverlay = "assembly";
			var layers = new Dictionary<string, IReadOnlyList<string>>();
			if ( Building ) layers["assembly"] = [clip];
			else if ( Level == 3 ) layers["rockets"] = ["fire_rocket"];
			_animation.OverlayLayers = layers;
		}
		if ( !_animation.Ensure( Renderer, [("idle_off", true), ("aim_nat", true)], "idle_off" ) ) return;
		if ( Building )
		{
			_animation.SampleOverlay( clip, Progress );
			while ( _nextAssemblyEvent < _assemblyEvents.Length && _assemblyEvents[_nextAssemblyEvent].Cycle <= Progress )
				ApplyAssemblyEvent( _assemblyEvents[_nextAssemblyEvent++] );
			_firstSample = false;
		}
		_animation.SetPoseParameter( "aim_yaw", -Aim.yaw );
		_animation.SetPoseParameter( "aim_pitch", -Aim.pitch );
		_animation.Tick();
		if ( !Application.IsDedicatedServer ) UpdateDamageEffect();
	}

	void ApplyAssemblyEvent( SourceModelSequenceData.Event evt )
	{
		// Restore bodygroups through the current cycle on join. Only newly crossed events make sound.
		switch ( evt.Name )
		{
			case "AE_CL_ENABLE_BODYGROUP":
			case "AE_CL_DISABLE_BODYGROUP":
				Renderer.SetBodyGroup( evt.Options, evt.Name == "AE_CL_ENABLE_BODYGROUP" ? 1 : 0 );
				break;
			case "AE_CL_BODYGROUP_SET_VALUE":
				if ( evt.Options.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is [var group, var value] && int.TryParse( value, out var index ) )
					Renderer.SetBodyGroup( group, index );
				break;
			default:
				if ( !_firstSample && !Application.IsDedicatedServer && Sounds.IsSoundEvent( evt ) && Sounds.Sound( evt.Options, "tf2" ) is { } sound )
					GameObject.PlaySound( sound );
				break;
		}
	}

	void UpdateDamageEffect()
	{
		var stage = Building ? 0 : (Health / MaxHealth) switch { < 0.25f => 4, < 0.45f => 3, < 0.65f => 2, < 0.85f => 1, _ => 0 };
		if ( stage == _damageStage ) return;
		_damageStage = stage;
		if ( _smoke.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _smoke );
		if ( stage > 0 && Renderer.GetAttachmentObject( Level == 3 ? "sentrydamage" : "build_point_0" ) is { } attachment )
			_smoke = MountedEffects.Attach( $"sentrydamage_{stage}", attachment, "tf2" );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Blue != Tf2Teams.IsBlue( e.Source?.GetComponentInParent<PlayerController>() ) ? null : new IPressable.Tooltip(
		(Building ? $"Building level {Level} ({Progress:P0})" : Health < MaxHealth ? $"Repair sentry ({Health:0}/{MaxHealth})"
		: Level < Data.MaxLevel ? $"Upgrade sentry ({UpgradeMetal}/{UpgradeCost})" : $"Resupply sentry ({Shells}/{ShellCapacity} shells, {Rockets}/20 rockets)")
		+ $"  |  You have {EngineerMetal.Get( e.Source.GameObject )} metal", "build", null );

	bool IPressable.CanPress( IPressable.Event e ) => false;
	// Looking at it shows its status, but only the wrench repairs, upgrades or refills it (see Wrench.Swing).
	bool IPressable.Press( IPressable.Event e ) => false;

	[Rpc.Host]
	public void RequestService( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Blue != Tf2Teams.IsBlue( player ) || _nextService > 0 || State == BuildingState.Upgrading ) return;
		if ( Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		if ( !EngineerMetal.HoldsWrench( player ) ) return;
		var point = WorldPosition + Vector3.Up * 32;
		if ( player.EyeTransform.Position.Distance( point ) > 96 ) return;
		var trace = Scene.Trace.Ray( player.EyeTransform.Position, point ).IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit && !trace.GameObject.IsDescendant( GameObject ) && trace.GameObject != GameObject ) return;
		_nextService = 0.8f;
		var contact = trace.EndPosition;
		if ( State == BuildingState.Constructing )
		{
			ServiceEffect( contact, true, "nutsnbolts_build" );
			_assisted = WrenchBoostSeconds;
			return;
		}
		string particle = null;
		if ( Health < MaxHealth )
		{
			// TF2: 3 health per metal, up to 100 health per hit.
			var wanted = (int)MathF.Ceiling( Math.Min( 100f, MaxHealth - Health ) / 3 );
			var spent = EngineerMetal.Take( player.GameObject, wanted );
			if ( spent > 0 )
			{
				Health = Math.Min( MaxHealth, Health + Math.Min( spent * 3f, 100f ) );
				particle = "nutsnbolts_repair";
			}
		}
		else if ( Level < Data.MaxLevel )
		{
			// TF2: each hit moves up to 25 metal from the player into the upgrade.
			var spent = EngineerMetal.Take( player.GameObject, Math.Min( 25, UpgradeCost - UpgradeMetal ) );
			if ( spent > 0 )
			{
				particle = "nutsnbolts_upgrade";
				UpgradeMetal += spent;
				if ( UpgradeMetal >= UpgradeCost )
				{
					Level++;
					Health = MaxHealth;
					UpgradeMetal = 0;
					Progress = 0;
					State = BuildingState.Upgrading;
					ServiceEffect( contact, true, particle );
					return;
				}
			}
		}
		// TF2: each hit also refills up to 40 shells at 1 metal each and, at level 3, up to 8 rockets at 2 metal each.
		var shells = EngineerMetal.Take( player.GameObject, Math.Min( 40, ShellCapacity - Shells ) );
		Shells += shells;
		var rockets = 0;
		if ( Level == 3 )
		{
			rockets = Math.Min( Math.Min( 8, 20 - Rockets ), EngineerMetal.Get( player.GameObject ) / 2 );
			rockets = EngineerMetal.Take( player.GameObject, rockets * 2 ) / 2;
			Rockets += rockets;
		}
		ServiceEffect( contact, particle is not null || shells > 0 || rockets > 0, particle );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ServiceEffect( Vector3 contact, bool useful, string particle )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( particle is not null ) MountedEffects.Spawn( particle, new Transform( contact ), "tf2" );
		var name = useful ? "Weapon_Wrench.HitBuilding_Success" : "Weapon_Wrench.HitBuilding_Failure";
		if ( Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, contact );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, WorldPosition );
	}

	protected override void OnDestroy()
	{
		_animation.Dispose();
		base.OnDestroy();
	}
}

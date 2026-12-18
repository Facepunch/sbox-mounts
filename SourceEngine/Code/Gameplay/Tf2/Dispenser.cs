using System;
using Sandbox.Npcs;
using Sandbox.ModelEditor.Nodes;

namespace Source1.Tf2;

/// <summary>
/// Engineer Dispenser. Structure copied from SentryGun.cs: same definition/prefab pattern,
/// same host-authoritative sync, wrench service (repair / upgrade) and assembly animation.
///
/// NOT VERIFIED AGAINST THE REAL TF2 FILES (check these first if something looks wrong):
///   - model names in ModelFor(), sequence names in the *Clip constants
///   - sound names (missing sounds are skipped silently, like the sentry's)
///   - the tuning constants (taken from memory of TF2)
/// Heal() and GiveAmmo() follow Hl2/Pickup.cs (Npcs.HealthOf, BaseInventoryComponent.GiveAmmo).
/// </summary>
[Title( "Engineer Dispenser" )]
[Category( "Team Fortress 2" )]
public sealed class Dispenser : Component, Component.IDamageable, Component.IPressable, IEngineerBuilding
{
	public enum BuildingState { Constructing, Upgrading, Active }

	// ---- Tuning (from memory of TF2; adjust freely) ----
	static Tf2BuildingData Data => Tf2BuildingData.Dispenser;
	static float BuildSeconds => Data.Level( 1 ).BuildSeconds;
	const float WrenchBoost = 1.5f;   // added to the normal build speed, so 2.5x while boosted
	const float WrenchBoostSeconds = 1f; // how long each hit's boost lasts; another hit restarts it
	float UpgradeSeconds => Data.Level( Level ).BuildSeconds; // Level has already gone up when the upgrade plays
	const float DispenseInterval = 1f;
	/// <summary>
	/// How close a player's body has to come to the dispenser's middle to be healed. The wiki gives no radius; in game a
	/// dispenser reaches players standing about a body length away, so this is tuned to that.
	/// </summary>
	const float Range = 90f;
	const int MetalCapacity = 400;
	const float MetalInterval = 5f;
	const float SoundVolume = 0.55f; // 1 = TF2's own volume

	// ---- Animation sequence names (verify in the model) ----
	// The dispenser models call their resting pose "ref"; they have no "idle".
	const string IdleClip = "ref";
	const string BuildClip = "build";
	const string UpgradeClip = "upgrade";

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool Blue { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public int Level { get; private set; } = 1;
	[Sync( SyncFlags.FromHost )] public BuildingState State { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Progress { get; private set; }
	[Sync( SyncFlags.FromHost )] public int UpgradeMetal { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Metal { get; private set; }
	/// <summary>Whether the last pulse gave anyone anything. Every client plays the heal loop while this is set.</summary>
	[Sync( SyncFlags.FromHost )] public bool Dispensing { get; private set; }

	public float MaxHealth => Data.MaxHealth( Level );
	float HealPerSecond => Level switch { 1 => 10, 2 => 15, _ => 20 };
	float AmmoFraction => Level switch { 1 => 0.2f, 2 => 0.3f, _ => 0.4f };
	int MetalPerPulse => Level switch { 1 => 40, 2 => 50, _ => 60 };
	bool Building => State is BuildingState.Constructing or BuildingState.Upgrading;
	public bool CanPickUp => !Building && Health > 0;

	TimeUntil _nextService, _assisted, _nextMetal, _nextDispense;
	readonly AnimationPlayer _animation = new() { UseBlendGrids = true };
	DispenserMeter _meter;
	DispenserBeams _beams;
	Model _animatedModel;
	int _modelLevel;
	bool _assemblyModel;
	SourceModelSequenceData.Event[] _assemblyEvents = [];
	int _nextAssemblyEvent;
	bool _firstSample;
	SoundHandle _healSound;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var blue in new[] { false, true } )
			yield return new( "tf2", EntityKind.Building, blue ? "dispenser_blu" : "dispenser", $"Dispenser ({(blue ? "BLU" : "RED")})", "models/buildables/dispenser_light.mdl", IdleClip )
			{
				ModelPath = "models/buildables/dispenser.mdl",
				Build = p =>
				{
					p.Root.NetworkMode = NetworkMode.Object;
					p.AddModel( p.Root, bones: true );
					var dispenser = p.Root.AddComponent<Dispenser>();
					dispenser.Blue = blue;
					dispenser.Renderer = p.Renderer;
					var box = p.Root.AddComponent<BoxCollider>();
					box.Center = Vector3.Up * 28;
					box.Scale = new Vector3( 48, 48, 56 );
				}
			};
	}

	/// <summary>Model for a level. Construction/upgrade uses the base model, finished uses the "_light" one (verify).</summary>
	static string ModelFor( int level, bool building )
	{
		var suffix = level == 1 ? "" : $"_lvl{level}";
		return $"models/buildables/dispenser{suffix}{(building ? "" : "_light")}.mdl";
	}

	// Same team rules as SentryGun.DispositionOf, so RED serves players and BLU serves enemies.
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
			var go = new GameObject( false, "Dispenser debris" ) { WorldTransform = WorldTransform };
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
		if ( Networking.IsHost )
		{
			AdvanceConstruction();
			Think();
		}
		Animate();
		UpdateHealSound();
		if ( !Application.IsDedicatedServer )
		{
			_meter ??= new DispenserMeter( this );
			_meter.Update( Renderer, !Building && Health > 0, Metal / (float)MetalCapacity, Blue );
			_beams ??= new DispenserBeams();
			_beams.Update( Renderer, !Building && Health > 0 && !Tf2Sapper.IsSapped( GameObject ), Blue, PlayersInReach );
		}
	}

	void AdvanceConstruction()
	{
		if ( !Building ) return;
		var duration = State == BuildingState.Upgrading ? UpgradeSeconds : BuildSeconds;
		var step = Math.Min( 1 - Progress, Time.Delta * (_assisted > 0 && State == BuildingState.Constructing ? 1 + WrenchBoost : 1) / duration );
		Progress += step;
		if ( State == BuildingState.Constructing ) Health = Math.Min( MaxHealth, Health + step * (MaxHealth - 1) );
		if ( Progress < 1 ) return;
		if ( State == BuildingState.Constructing ) Health = MathF.Round( Health, 3 );
		State = BuildingState.Active;
		PlaySound( "Building_Dispenser.Built" );
	}

	/// <summary>Host only: generate metal and pulse healing/ammo to friendlies in range.</summary>
	void Think()
	{
		if ( Building || Health <= 0 || Tf2Sapper.IsSapped( GameObject ) )
		{
			Dispensing = false;
			return;
		}

		if ( _nextMetal <= 0 )
		{
			_nextMetal = MetalInterval;
			Metal = Math.Min( MetalCapacity, Metal + MetalPerPulse );
		}

		if ( _nextDispense > 0 ) return;
		_nextDispense = DispenseInterval;

		var delivered = false;
		foreach ( var player in PlayersInReach() )
		{
			delivered |= Heal( player.GameObject, HealPerSecond * DispenseInterval );
			delivered |= GiveAmmo( player.GameObject, AmmoFraction );
		}

		Dispensing = delivered;
	}

	/// <summary>Living friendly players in range and in sight: who the dispenser heals, and who gets a beam.</summary>
	IEnumerable<PlayerController> PlayersInReach()
	{
		var middle = WorldPosition + Vector3.Up * 32;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.IsValid() || DispositionOf( player.GameObject ) != Disposition.Friendly ) continue;
			if ( Npcs.HealthOf( player.GameObject ) is { Health: <= 0 } ) continue;
			// Measured to the nearest point of the player's body, so tall and short players reach it alike.
			var body = BBox.FromPositionAndSize( player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f),
				new Vector3( player.BodyRadius * 2, player.BodyRadius * 2, player.CurrentHeight ) );
			if ( body.ClosestPoint( middle ).Distance( middle ) > Range ) continue;
			var chest = player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f);
			var sight = Scene.Trace.Ray( middle, chest ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( sight.Hit && sight.GameObject != player.GameObject && !sight.GameObject.IsDescendant( player.GameObject ) ) continue;
			yield return player;
		}
	}

	/// <summary>The heal sound is a loop, so keep one playing while dispensing instead of starting another every pulse.</summary>
	void UpdateHealSound()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !Dispensing )
		{
			StopHealSound();
			return;
		}
		if ( _healSound.IsValid() ) return;
		if ( Sounds.Sound( "Building_Dispenser.Heal", "tf2" ) is { } sound ) _healSound = Quieter( Sound.Play( sound, WorldPosition ) );
	}

	void StopHealSound()
	{
		if ( _healSound.IsValid() ) _healSound.Stop( 0.2f );
		_healSound = null;
	}

	static SoundHandle Quieter( SoundHandle handle )
	{
		if ( handle.IsValid() ) handle.Volume *= SoundVolume;
		return handle;
	}

	/// <summary>Adds health the same way Hl2/Pickup.cs does. Returns true if any health was added.</summary>
	bool Heal( GameObject target, float amount )
	{
		if ( Npcs.HealthOf( target ) is not { } health || health.Health >= health.MaxHealth ) return false;
		health.Health = Math.Min( health.MaxHealth, health.Health + amount );
		return true;
	}

	/// <summary>
	/// Gives a fraction of the reserve of every ammo type the player's weapons use, as TF2's dispenser refills all of a
	/// player's weapons, and moves metal from the dispenser's own store into an Engineer's metal. Returns true if anything
	/// was given.
	/// </summary>
	bool GiveAmmo( GameObject target, float fraction )
	{
		var given = false;
		var inventory = target.GetComponent<BaseInventoryComponent>();
		if ( inventory.IsValid() )
		{
			var types = inventory.Items.OfType<BaseCombatWeapon>().Where( x => x.UsesAmmo )
				.SelectMany( x => new[] { x.PrimaryAmmoType, x.SecondaryAmmoType } ).Where( x => x is not null ).Distinct();
			foreach ( var ammo in types )
				given |= Refill( inventory, ammo, fraction ) > 0;
		}

		var metal = EngineerMetal.Give( target, Math.Min( MetalPerPulse, Metal ) );
		Metal -= metal;
		return given || metal > 0;
	}

	static int Refill( BaseInventoryComponent inventory, BaseAmmoResource ammo, float fraction )
	{
		var amount = (int)MathF.Ceiling( ammo.MaxReserve * fraction );
		return amount > 0 ? inventory.GiveAmmo( ammo, amount ) : 0;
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
			var path = ModelFor( Level, Building );
			if ( loader.ModelPath != path ) loader.ChangeModel( path );
		}
		var model = Renderer.Model;
		if ( !Renderer.Enabled || !model.IsValid() ) return;
		var clip = Level == 1 ? BuildClip : UpgradeClip;
		if ( _animatedModel != model )
		{
			_animatedModel = model;
			_nextAssemblyEvent = 0;
			_firstSample = true;
			_assemblyEvents = Building ? ModelSequences.Of( model ).Get( clip )?.Events.OrderBy( e => e.Cycle ).ToArray() ?? [] : [];
			Renderer.MaterialGroup = model.GetMaterialGroupName( Blue ? 1 : 0 );
			_animation.Dispose();
			_animation.Gestures = [];
			_animation.TimeControlledOverlay = "assembly";
			var layers = new Dictionary<string, IReadOnlyList<string>>();
			if ( Building ) layers["assembly"] = [clip];
			_animation.OverlayLayers = layers;
		}
		// The assembly overlay needs a base clip to play over. If the model has no resting pose, use the assembly clip
		// itself: the overlay covers it completely, and its sounds are muted because ApplyAssemblyEvent plays them.
		var rest = ModelSequences.Of( model ).Get( IdleClip ) is null && Building ? clip : IdleClip;
		_animation.PlaysEventSound = rest == clip ? (_ => false) : null;
		if ( !_animation.Ensure( Renderer, [(rest, true)], rest ) ) return;
		if ( Building )
		{
			_animation.SampleOverlay( clip, Progress );
			while ( _nextAssemblyEvent < _assemblyEvents.Length && _assemblyEvents[_nextAssemblyEvent].Cycle <= Progress )
				ApplyAssemblyEvent( _assemblyEvents[_nextAssemblyEvent++] );
			_firstSample = false;
		}
		_animation.Tick();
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
					Quieter( GameObject.PlaySound( sound ) );
				break;
		}
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Blue != Tf2Teams.IsBlue( e.Source?.GetComponentInParent<PlayerController>() ) ? null : new IPressable.Tooltip(
		(Building ? $"Building level {Level} ({Progress:P0})" : Health < MaxHealth ? $"Repair dispenser ({Health:0}/{MaxHealth})"
		: Level < Data.MaxLevel ? $"Upgrade dispenser ({UpgradeMetal}/{UpgradeCost})" : $"Dispenser ({Metal}/{MetalCapacity} metal)")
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
		var point = WorldPosition + Vector3.Up * 28;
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
			var spent = SpendMetal( player.GameObject, wanted );
			if ( spent > 0 )
			{
				Health = Math.Min( MaxHealth, Health + Math.Min( spent * 3f, 100f ) );
				particle = "nutsnbolts_repair";
			}
		}
		else if ( Level < Data.MaxLevel )
		{
			// TF2: each hit moves up to 25 metal from the player into the upgrade.
			var spent = SpendMetal( player.GameObject, Math.Min( 25, UpgradeCost - UpgradeMetal ) );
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
		ServiceEffect( contact, particle is not null, particle );
	}

	int UpgradeCost => Data.Level( Level ).UpgradeCost;

	/// <summary>Takes up to <paramref name="wanted"/> metal from the player's metal pool and returns how much was taken.</summary>
	static int SpendMetal( GameObject player, int wanted ) => EngineerMetal.Take( player, wanted );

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
		// Reuses the sentry's explosion sound, which is known to exist.
		if ( Sounds.Sound( "Building_Dispenser.Explode", "tf2" ) is { } sound ) Quieter( Sound.Play( sound, origin ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( string name )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } sound ) Quieter( Sound.Play( sound, WorldPosition ) );
	}

	protected override void OnDestroy()
	{
		StopHealSound();
		_animation.Dispose();
		_meter?.Dispose();
		_beams?.Dispose();
		_beams = null;
		_meter = null;
		base.OnDestroy();
	}
}

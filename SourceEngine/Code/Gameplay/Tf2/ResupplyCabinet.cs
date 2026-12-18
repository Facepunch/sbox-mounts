using System;

namespace Source1.Tf2;

/// <summary>
/// The resupply cabinet. A player who walks up to its doors gets full health, metal, ammo and loaded clips for the weapons
/// they carry, and loses afterburn, Jarate, Mad Milk and bleeding (TF2 wiki), at most once every three seconds. Model,
/// animation and sound names were checked in the TF2 files.
/// </summary>
[Title( "Resupply Cabinet" )]
[Category( "Team Fortress 2" )]
public sealed class ResupplyCabinet : Component
{
	const string CabinetModel = "models/props_gameplay/resupply_locker.mdl";
	const float NextUseSeconds = 3;
	const float OpenSeconds = 2;
	const float Reach = 48; // in front of the doors
	const float FrontOfDoors = 19;
	const float HalfWidth = 32;

	static readonly (string Name, bool Loop)[] Clips = [("idle", true), ("open", false), ("close", false)];

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Sync( SyncFlags.FromHost )] public bool IsOpen { get; private set; }

	TimeUntil _close, _nextCheck;
	readonly Dictionary<PlayerController, TimeUntil> _nextUse = new();
	readonly HashSet<PlayerController> _served = [];
	readonly AnimationPlayer _animation = new();
	bool _hasOpened;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		yield return new( "tf2", EntityKind.Charger, "resupply_cabinet", "Resupply Cabinet", CabinetModel, "idle" )
		{
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.AddModel( p.Root, bones: true );
				p.Root.AddComponent<ResupplyCabinet>().Renderer = p.Renderer;
				var box = p.Root.AddComponent<BoxCollider>();
				box.Center = new Vector3( 1.5f, 0, 56.5f );
				box.Scale = new Vector3( 35, 64, 113 );
			}
		};
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost ) Think();
		Animate();
	}

	/// <summary>Host only: resupply whoever is at the doors.</summary>
	void Think()
	{
		if ( IsOpen && _close <= 0 ) IsOpen = false;
		if ( _nextCheck > 0 ) return;
		_nextCheck = 0.1f;

		foreach ( var gone in _nextUse.Keys.Where( x => !x.IsValid() ).ToArray() ) _nextUse.Remove( gone );
		_served.RemoveWhere( x => !x.IsValid() );

		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !AtDoors( player ) )
			{
				_served.Remove( player );
				continue;
			}
			if ( _nextUse.TryGetValue( player, out var wait ) && wait > 0 ) continue;
			if ( Npcs.HealthOf( player.GameObject ) is { Health: <= 0 } ) continue;
			// Always open for someone who walks up. While they stand there, only when they have used something.
			if ( !_served.Add( player ) && !NeedsSupplies( player.GameObject ) ) continue;

			_nextUse[player] = NextUseSeconds;
			Resupply( player.GameObject );
			IsOpen = true;
			_close = OpenSeconds;
			PlaySupplySound( player.GameObject );
		}
	}

	bool AtDoors( PlayerController player )
	{
		var local = WorldTransform.PointToLocal( player.WorldPosition );
		return local.x > 0 && local.x < FrontOfDoors + Reach && MathF.Abs( local.y ) < HalfWidth + 16 && local.z > -40 && local.z < 80;
	}

	static IEnumerable<BaseAmmoResource> AmmoFor( BaseInventoryComponent inventory ) => inventory.Items.OfType<BaseCombatWeapon>()
		.Where( x => x.UsesAmmo ).SelectMany( x => new[] { x.PrimaryAmmoType, x.SecondaryAmmoType } ).Where( x => x is not null ).Distinct();

	const Tf2Cond Cleared = Tf2Cond.Jarated | Tf2Cond.Milked | Tf2Cond.Bleeding;

	/// <summary>Whether a visit would change anything for this player.</summary>
	internal static bool NeedsSupplies( GameObject player )
	{
		if ( Npcs.HealthOf( player ) is { } health && health.Health < health.MaxHealth ) return true;
		if ( EngineerMetal.IsEngineer( player ) && EngineerMetal.Get( player ) < EngineerMetal.MaxMetal ) return true;
		if ( (Tf2Status.Of( player ) & (Cleared | Tf2Cond.Burning)) != 0 ) return true;
		if ( Tf2SniperWearable.WornBy<Tf2Razorback>( player ) is { Ready: false } ) return true;
		var inventory = player.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return false;
		return AmmoFor( inventory ).Any( x => inventory.GetAmmo( x ) < x.MaxReserve )
			|| inventory.Items.OfType<BaseCombatWeapon>().Any( x => x.UsesPrimaryClip && x.Clip1 < x.ClipMaxSize );
	}

	/// <summary>On the host: full health, metal, ammo and clips, and the debuffs a cabinet washes off.</summary>
	internal static void Resupply( GameObject player )
	{
		if ( Npcs.HealthOf( player ) is { } health && health.Health < health.MaxHealth ) health.Health = health.MaxHealth;
		EngineerMetal.Give( player, EngineerMetal.MaxMetal );
		Tf2Conditions.Extinguish( player );
		foreach ( var cond in new[] { Tf2Cond.Jarated, Tf2Cond.Milked, Tf2Cond.Bleeding } ) Tf2Status.Remove( player, cond );
		Tf2SniperWearable.WornBy<Tf2Razorback>( player )?.Restore();
		var inventory = player.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;
		foreach ( var ammo in AmmoFor( inventory ).ToArray() )
		{
			var missing = ammo.MaxReserve - inventory.GetAmmo( ammo );
			if ( missing > 0 ) inventory.GiveAmmo( ammo, missing );
		}
		foreach ( var weapon in inventory.Items.OfType<BaseCombatWeapon>() )
			if ( weapon.UsesPrimaryClip && weapon.Clip1 < weapon.ClipMaxSize ) weapon.Clip1 = weapon.ClipMaxSize;
	}

	/// <summary>Only the resupplied player hears it, as in TF2, where the sound has no falloff.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySupplySound( GameObject player ) => SupplySound( player, WorldPosition );

	internal static void SupplySound( GameObject player, Vector3 position )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() || player.GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		if ( Sounds.Sound( "Regenerate.Touch", "tf2" ) is { } sound ) Sound.Play( sound, position );
	}

	void Animate()
	{
		if ( !Renderer.IsValid() || !Renderer.Enabled || !Renderer.Model.IsValid() ) return;
		if ( !_animation.Ensure( Renderer, Clips, "idle" ) ) return;
		_hasOpened |= IsOpen;
		_animation.Play( IsOpen ? "open" : _hasOpened ? "close" : "idle" );
		_animation.Tick();
	}

	protected override void OnDestroy()
	{
		_animation.Dispose();
		base.OnDestroy();
	}
}

/// <summary>
/// A TF2 map's resupply area (func_regenerate): players inside get what <see cref="ResupplyCabinet"/> gives, at most
/// once every three seconds, and the map's cabinet model named by <see cref="Cabinet"/> swings its doors open. A zone
/// marked for one team serves only that team's players; players without a team are served everywhere.
/// </summary>
[Title( "Resupply Area" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2RegenerateZone : PlayerTrigger
{
	const float NextUseSeconds = 3;
	const float OpenSeconds = 2;

	/// <summary>The targetname of the cabinet prop whose doors open.</summary>
	[Property] public string Cabinet { get; set; }
	/// <summary>The map's team for this area: 2 for RED, 3 for BLU, anything else for both.</summary>
	[Property] public int TeamNumber { get; set; }

	readonly Dictionary<GameObject, TimeUntil> _nextUse = new();
	TimeUntil _close;
	bool _open;

	bool Serves( PlayerController player )
	{
		if ( !Tf2Teams.HasTeam( player ) || TeamNumber is not (2 or 3) ) return true;
		return Tf2Teams.IsBlue( player ) == (TeamNumber == 3);
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost || Disabled ) return;
		foreach ( var gone in _nextUse.Keys.Where( x => !x.IsValid() ).ToArray() ) _nextUse.Remove( gone );
		foreach ( var actor in Occupants.ToArray() )
		{
			if ( actor.GetComponent<PlayerController>() is not { } player || !Serves( player ) ) continue;
			if ( _nextUse.TryGetValue( actor, out var wait ) && wait > 0 || !ResupplyCabinet.NeedsSupplies( actor ) ) continue;
			_nextUse[actor] = NextUseSeconds;
			ResupplyCabinet.Resupply( actor );
			Supplied( actor );
			SetDoors( true );
		}
		if ( _open && _close <= 0 ) SetDoors( false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Supplied( GameObject player ) => ResupplyCabinet.SupplySound( player, WorldPosition );

	void SetDoors( bool open )
	{
		if ( open ) _close = OpenSeconds;
		if ( _open == open ) return;
		_open = open;
		if ( string.IsNullOrEmpty( Cabinet ) ) return;
		foreach ( var prop in Scene.Directory.FindByName( Cabinet ) )
			prop.GetComponentInChildren<PropAnimation>( true )?.SetAnimation( open ? "open" : "close" );
	}
}

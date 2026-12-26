using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Npcs;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

public sealed class WolfBonus : Component
{
	[Property] public WolfWorld World { get; set; }
	[Property] public bool FromSpear { get; set; }
	[Property] public bool Catalogue { get; set; }
	[Property] public bool IsDrop { get; set; }
	[Property] public int Item { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Changed ) )] public Vector3 Drop { get; internal set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Consumed ) )] public bool Taken { get; internal set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( ChangeDrop ) )] public bool MachineGun { get; internal set; }
	internal int Pickup => MachineGun ? 27 : Item;
	void ChangeDrop( bool old, bool value )
	{
		if ( visual.IsValid() ) visual.Sprite = World.Image( value ? 29 : 28 );
	}
	SpriteRenderer visual;
	internal bool Available => !Taken && (!IsDrop || Drop != Vector3.Zero);
	protected override void OnStart()
	{
		if ( Catalogue )
		{
			if ( !IsDrop ) visual = GetComponent<SpriteRenderer>();
			if ( Networking.IsHost )
			{
				World = WolfWorld.ForInventory( this, FromSpear );
				World.Bonuses.Add( this );
			}
		}
		Refresh();
	}
	protected override void OnDestroy()
	{
		if ( Catalogue && World.IsValid() ) World.Bonuses.Remove( this );
	}
	void Changed( Vector3 old, Vector3 value ) => Refresh();
	void Consumed( bool old, bool value ) => Refresh();
	void Refresh()
	{
		if ( IsDrop ) LocalPosition = Drop;
		if ( !Available )
		{
			if ( visual.IsValid() )
			{
				if ( visual.GameObject != GameObject ) visual.GameObject.Destroy();
				else visual.Enabled = false;
			}
			return;
		}
		if ( visual.IsValid() || Application.IsHeadless || !World.IsValid() ) return;
		var obj = GameObject;
		if ( IsDrop )
		{
			obj = new GameObject( GameObject, true, "Dropped pickup sprite" ) { NetworkMode = NetworkMode.Never };
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			obj.AddComponent<DropSpriteDepth>();
		}
		visual = World.Billboard( obj, Pickup == 52 ? 28 : Pickup + 2, new Vector2( Height / 72 * 64 ) );
	}
}

// The two-unit vertical drop offset leaves both upright quads coplanar.
// Move only the local sprite a fraction of a texel toward the camera.
public sealed class DropSpriteDepth : Component
{
	protected override void OnPreRender()
	{
		if ( !Scene.Camera.IsValid() ) return;
		var back = -Scene.Camera.WorldRotation.Forward.WithZ( 0 );
		WorldPosition = GameObject.Parent.WorldPosition + back.Normal * 0.25f;
	}
}

// sv_wolf3d_foreign_gunfire: a fired volley counts even without an impact.
public sealed class WolfGunfireListener : Component, BaseCombatWeapon.IEvents
{
	internal WolfWorld World;
	protected override void OnDisabled()
	{
		// Despawn and replacement can happen before the next registry count.
		if ( World.IsValid() ) World.InvalidateShooters();
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( name != WeaponEvents.Attack || !Networking.IsHost || !World.IsValid() || !World.Active ||
			!weapon.IsValid() || weapon is WolfGun || World.Simulation == null ||
			!weapon.AttackDamageTags.Contains( "bullet" ) ) return;
		if ( weapon.Holder is BaseNpc npc )
		{
			if ( !npc.IsValid() || npc.GameObject != GameObject || npc.Health <= 0 || !World.Portable && World.Index( npc.WorldPosition ) < 0 ) return;
		}
		else if ( !weapon.IsHeld || weapon.Owner?.GameObject != GameObject || World.Attacker( GameObject ) == null ) return;
		World.ReportShot( GameObject );
	}

	internal static WolfGunfireListener Attach( GameObject owner, WolfWorld world )
	{
		var listener = owner.GetComponent<WolfGunfireListener>() ?? owner.AddComponent<WolfGunfireListener>();
		if ( listener.World == world ) return listener;
		listener.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
		listener.World = world;
		return listener;
	}
}

public sealed partial class WolfWorld
{
	[Property] public List<WolfBonus> Bonuses { get; set; } = [];
	[Property] public float GatlingDuration { get; set; }
	[Sync( SyncFlags.FromHost )] public int Keys { get; private set; }
	readonly Dictionary<PlayerController, Loadout> kits = [];
	// Connection survives a pawn respawn. Never retain old pawns or their weapons here.
	readonly Dictionary<Connection, Equipment> progress = [];

	sealed class Loadout
	{
		internal readonly Equipment State;
		readonly string mount;
		internal readonly WolfGun[] Guns = new WolfGun[4];
		internal readonly BaseInventoryComponent Inventory;
		internal readonly PlayerController Player;
		internal readonly Action<int> Shoot;
		internal WolfGun current;
		internal WolfGunfireListener Listener;

		internal int LastTile = -1;
		internal Loadout( WolfWorld world, PlayerController p, BaseInventoryComponent inv, Equipment state )
		{
			mount = world.MountId;
			Player = p; Inventory = inv; State = state;
			Shoot = tier => world.Shoot( this, tier );
			foreach ( var item in inv.Items )
				if ( item is WolfGun existing ) Guns[existing.Tier] = existing;
			if ( !world.Portable )
			{
				var arrival = world.TakeArrival( p );
				int weapons = arrival?.Weapons ?? 3;
				for ( int tier = 0; tier < 4; tier++ )
					if ( (weapons & (1 << tier)) != 0 ) Give( tier );
				if ( arrival != null )
				{
					State.Restore( arrival.Progress );
					State.Rank = Guns[3].IsValid() ? 3 : Guns[2].IsValid() ? 2 : 1;
					if ( p.GetComponentInParent<IDamageable>() is { } vitals ) vitals.Health = arrival.Health;
				}
				Select( arrival?.Equipped ?? 1 );
			}
			else
			{
				State.Rank = State.Chosen = 0;
				State.Ammo = 0;
				foreach ( var gun in Guns )
					if ( gun.IsValid() ) Register( gun );
			}
		}
		internal void Register( WolfGun gun )
		{
			Guns[gun.Tier] = gun;
			if ( gun.Tier == 0 ) return;
			if ( !gun.ReserveIssued ) State.Ammo = Math.Min( 99, State.Ammo + 8 );
			gun.ReserveIssued = true;
			State.Rank = Math.Max( State.Rank, gun.Tier );
			State.Chosen = State.Rank;
		}
		internal void ReleaseMissing()
		{
			bool changed = false;
			for ( int i = 0; i < Guns.Length; i++ )
			{
				var gun = Guns[i];
				if ( gun is null || gun.IsValid() && gun.Inventory == Inventory ) continue;
				Guns[i] = null;
				changed = true;
			}
			if ( !changed ) return;
			// Both mounts can occupy the same tier. Retain a sibling still in this inventory.
			foreach ( var item in Inventory.Items )
				if ( item is WolfGun owned && !Guns[owned.Tier].IsValid() ) Register( owned );
			State.Rank = Guns[3].IsValid() ? 3 : Guns[2].IsValid() ? 2 : Guns[1].IsValid() ? 1 : 0;
			if ( !Guns[State.Chosen].IsValid() ) State.Chosen = State.Rank;
		}
		internal void Give( int tier )
		{
			if ( Guns[tier].IsValid() ) return;
			Guns[tier] = Inventory.Pickup( $"mount://{mount}/weapons/{tier}.prefab", tier ) as WolfGun;
			// Starting loadouts and map bonuses already credited the shared reserve.
			if ( Guns[tier].IsValid() ) Guns[tier].ReserveIssued = true;
		}
		internal void Select( int tier )
		{
			if ( Guns[tier].IsValid() ) Inventory.Switch( Guns[tier], false );
		}
		internal void Sync()
		{
			foreach ( var gun in Guns )
			{
				if ( !gun.IsValid() ) continue;
				if ( gun.Rounds != State.Ammo ) gun.Rounds = State.Ammo;
				if ( gun.Score != State.Score ) gun.Score = State.Score;
				if ( gun.Lives != State.Lives ) gun.Lives = State.Lives;
				int face = State.Grinning ? -1 : State.Expression != 0 ? State.Expression : State.Face;
				if ( gun.Face != face ) gun.Face = face;
				int frame = gun == current ? State.Frame : 0;
				if ( gun.Frame != frame ) gun.Frame = frame;
			}
		}
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent e )
	{
		if ( !Networking.IsHost || !e.Victim.IsValid() || e.Victim.GetComponent<PlayerController>() is not { } p ||
			!kits.TryGetValue( p, out var kit ) ) return;
		kit.State.Damaged( Spear && e.AcceptedDamage > 30 && e.Victim.GetComponentInParent<IDamageable>() is { Health: > 0 } );
	}

	internal bool TakeDuplicate( PlayerController player, int tier )
	{
		if ( !kits.TryGetValue( player, out var kit ) || !kit.Inventory.IsValid() ||
			player.GetComponentInParent<IDamageable>() is not { Health: > 0 } damage ) return false;
		int hp = (int)damage.Health;
		// The pistol carries a normal clip. The two automatic guns use GiveWeaponReal.
		return TakeBonus( kit, 25 + tier, ref hp, false );
	}

	bool TakeBonus( Loadout kit, int pickup, ref int hp, bool grant = true )
	{
		var state = kit.State;
		var p = kit.Player;
		int previous = state.Ammo, rank = state.Rank;
		if ( !state.Take( pickup, ref hp ) ) return false;
		if ( pickup == 28 ) state.Gatling( Time.Now, GatlingDuration );
		if ( pickup is 20 or 21 ) Keys |= 1 << (pickup - 20);
		if ( pickup == 49 ) PlayCue( 128, p.WorldPosition, !Spear );
		else if ( pickup is 34 or 38 ) PlayCue( Spear ? 18 : 22, p.WorldPosition );
		else PlayEffect( pickup switch
		{
			6 or 24 => 33,
			25 => 34,
			26 or 52 => 31,
			27 => 30,
			28 => 38,
			29 => 35,
			30 => 36,
			31 => 37,
			32 => 45,
			33 => 44,
			_ => 12
		}, p.WorldPosition );
		if ( grant && state.Rank > rank )
		{
			kit.Give( state.Rank );
			kit.Select( state.Rank );
			kit.current = kit.Guns[state.Rank];
		}
		else if ( previous == 0 && state.Ammo > 0 && state.Frame == 0 ) kit.Select( state.Chosen );
		return true;
	}

	void ServicePlayers( int tics )
	{
		foreach ( var p in controllers )
		{
			if ( !kits.TryGetValue( p, out var kit ) )
			{
				var inv = p.GetComponent<BaseInventoryComponent>();
				if ( !inv.IsValid() ) continue;
				var owner = p.Network.Owner;
				Equipment saved;
				if ( owner == null ) saved = new();
				else if ( !progress.TryGetValue( owner, out saved ) ) progress[owner] = saved = new();
				else saved.Respawn( Networking.IsActive && Networking.MaxPlayers > 1 );
				kits[p] = kit = new Loadout( this, p, inv, saved );
			}
			if ( !kit.Inventory.IsValid() ) { kits.Remove( p ); continue; }
			if ( !kit.Listener.IsValid() )
				kit.Listener = WolfGunfireListener.Attach( p.GameObject, this );
			if ( !Portable && !Completed )
			{
				int tile = Index( p.WorldPosition );
				if ( tile != kit.LastTile )
				{
					kit.LastTile = tile;
					if ( Simulation.ExitAt( tile, p.WorldPosition.z - WorldPosition.z ) ) FinishFloor( p, true );
				}
			}
			var state = kit.State;
			kit.ReleaseMissing();
			var active = kit.Inventory.ActiveItem as WolfGun;
			if ( active != kit.current )
			{
				state.Cancel();
				kit.current = active;
				if ( active.IsValid() )
				{
					if ( kit.Guns[active.Tier] != active ) kit.Register( active );
					if ( active.Tier == 3 && state.Rank < 3 ) state.Gatling( Time.Now, GatlingDuration );
					state.Rank = Math.Max( state.Rank, active.Tier );
					if ( active.Tier > 0 ) state.Chosen = active.Tier;
				}
			}
			var damage = p.GetComponentInParent<IDamageable>();
			state.FaceTick( Simulation, tics, Time.Now );
			if ( active.IsValid() )
			{
				state.Step( active.Tier, tics, active.Down || active.Pressed, kit.Shoot );
				active.Pressed = false;
				if ( state.Frame == 0 && state.Ammo == 0 && active.Tier != 0 ) kit.Select( 0 );
			}
			float reach = p.BodyRadius + 16;
			for ( int i = 0; i < Bonuses.Count; i++ )
			{
				var bonus = Bonuses[i];
				if ( !bonus.IsValid() || !bonus.Available ) continue;
				var delta = bonus.WorldPosition - p.WorldPosition;
				if ( MathF.Abs( delta.x ) > reach || MathF.Abs( delta.y ) > reach || delta.z < -32 || delta.z > p.BodyHeight ) continue;
				int hp = (int)damage.Health;
				if ( bonus.Pickup == 51 )
				{
					if ( Spear && MapSlot == 17 && !Completed )
					{
						bonus.Taken = true;
						FinishFloor( p, spearPickup: true );
					}
					continue;
				}
				if ( !TakeBonus( kit, bonus.Pickup, ref hp ) ) continue;
				bonus.Taken = true;
				if ( hp != (int)damage.Health ) damage.Health = hp;
				if ( bonus.Catalogue )
				{
					Bonuses.RemoveAt( i-- );
					bonus.World = null;
					bonus.GameObject.Destroy();
				}
			}
			while ( state.Rewards > 0 )
			{
				state.Rewards--;
				PlayEffect( 44, p.WorldPosition );
			}
			if ( Spear ) state.Waiting( Simulation, tics, p.WishVelocity.WithZ( 0 ).LengthSquared > 0 );
			kit.Sync();
		}
		foreach ( var p in kits.Keys )
			if ( !p.IsValid() ) kits.Remove( p );
		foreach ( var owner in progress.Keys )
			if ( owner != Connection.Local && !owner.IsActive ) progress.Remove( owner );
	}

	[ConVar( "wolf3d_death_drops" )] public static bool DeathDrops { get; set; } = true;
	bool dropsEnabled = true;

	void ServiceDrops()
	{
		if ( dropsEnabled == DeathDrops ) return;
		dropsEnabled = DeathDrops;
		if ( dropsEnabled ) return;
		for ( int i = Bonuses.Count - 1; i >= 0; i-- )
		{
			var bonus = Bonuses[i];
			if ( bonus.IsValid() && bonus.Catalogue && bonus.IsDrop ) bonus.GameObject.Destroy();
		}
	}

	internal void Defeated( WolfEnemy npc, GameObject attacker )
	{
		bool automatic = false;
		if ( attacker.IsValid() && attacker.GetComponentInParent<PlayerController>( true ) is { } p && kits.TryGetValue( p, out var kit ) )
		{
			if ( npc.Actor.SS )
				foreach ( var item in kit.Inventory.Items )
					if ( item is WolfGun { Tier: 2 or 3 } ) { automatic = true; break; }
			kit.State.Points( npc.Actor.Points );
			kit.State.Kills++;
			// Seated drivers can be outside the active floor controller list.
			if ( !targets.ContainsKey( p ) ) kit.Sync();
		}
		if ( !Spear && npc.Actor.EndsEpisode ) FinishBoss( npc, attacker );
		int dropped = npc.Actor.DropItem( automatic );
		if ( npc.Actor.Free )
		{
			if ( !DeathDrops || dropped < 0 ) return;
			// Use the floor drop renderer and the same two-unit offset. A
			// catalogue prefab may never have been loaded on this host.
			var pickup = new GameObject( GameObject, false, "Enemy drop" );
			var bonus = pickup.AddComponent<WolfBonus>();
			bonus.World = this;
			bonus.Catalogue = bonus.IsDrop = true;
			bonus.Item = dropped;
			bonus.Drop = npc.WorldPosition - WorldPosition + Vector3.Up * 2;
			pickup.Enabled = true;
			pickup.NetworkSpawn( true, null );
		}
		else if ( npc.Loot.IsValid() )
		{
			npc.Loot.MachineGun = dropped == 27;
			npc.Loot.Drop = npc.LocalPosition + Vector3.Up * 2;
		}
	}

	int WeaponDistance( Vector3 from, Vector3 to )
	{
		static int Delta( float a, float b ) => Math.Abs( (int)MathF.Floor( a / Tile ) - (int)MathF.Floor( b / Tile ) );
		from -= WorldPosition;
		to -= WorldPosition;
		return Math.Max( Delta( from.x, to.x ), Delta( from.y, to.y ) );
	}

	// weapon_wolf3d_base.lua NPCPrimaryAttack and NPCMeleeAttack. The NPC's
	// combat schedule owns target selection. No player ammo or aim cone here.
	internal void NpcWeaponShot( WolfGun gun, BaseNpc npc, GameObject target )
	{
		bool knife = gun.Tier == 0;
		bool guest = gun.FromSpear != Spear;
		if ( knife ) PlayCue( 64 + 23, npc.WorldPosition, guest, gun );
		if ( !target.IsValid() || target.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ) return;
		if ( knife && npc.WorldPosition.Distance( target.WorldPosition ) > 144 ) return;
		var origin = knife ? npc.EyePosition : gun.Muzzle( npc );
		var center = target.GetBounds().Center;
		var trace = Scene.Trace.Ray( origin, center ).IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger", "wolfdecor" ).Run();
		bool clear = !trace.Hit || trace.GameObject == target || trace.GameObject?.GetComponentInParent<IDamageable>() == victim;
		if ( knife && !clear ) return;
		var part = trace.Hit ? trace.GameObject : target;
		var vehicle = knife ? null : VehicleRoot( part );
		var destination = vehicle.IsValid() ? vehicle : target;
		int amount = Equipment.Damage( Simulation, gun.Tier, WeaponDistance( npc.WorldPosition, destination.WorldPosition ), false );
		if ( !knife )
		{
			gun.ReportGunfire();
			if ( !gun.IsValid() || !npc.IsValid() ) return;
			PlayCue( gun.Tier == 1 ? 5 : gun.Tier == 2 ? 4 : 6, npc.WorldPosition, guest, gun );
			PlayerShot( npc.GameObject, origin, trace.Hit ? trace.EndPosition : center );
			if ( vehicle.IsValid() )
			{
				if ( amount >= 0 ) ReportShot( npc.GameObject );
				VehicleHit( vehicle, part, npc.GameObject, gun.GameObject, trace.Hit ? trace.EndPosition : center, amount, gun.Tier is 1 or 2, false );
				return;
			}
		}
		if ( !clear || amount < 0 || knife && amount == 0 ) return;
		if ( !knife ) ReportShot( npc.GameObject );
		var hit = new DamageInfo( amount, npc.GameObject, gun.GameObject ) { Position = trace.Hit ? trace.EndPosition : center };
		hit.Tags.Add( knife ? "slash" : "bullet" );
		if ( victim is WolfEnemy enemy ) enemy.SourceHit( amount, npc.GameObject, hit );
		else victim.OnDamage( hit );
	}

	void Shoot( Loadout kit, int gun )
	{
		var p = kit.Player;
		kit.current.AttackGesture();
		var eye = p.EyePosition;
		var aim = p.EyeAngles;
		if ( gun == 0 ) PlayCue( 64 + 23, p.WorldPosition, weapon: kit.current );
		float range = gun == 0 ? 144 : 8192;
		float cone = kit.current.HalfCone;
		float best = range * range;
		Component selected = null;
		Vector3 center = default;
		void Consider( Component candidate, Vector3 point )
		{
			var offset = point - eye;
			if ( offset.LengthSquared >= best || offset.WithZ( 0 ).LengthSquared <= 1 ) return;
			var angle = offset.EulerAngles;
			if ( MathF.Abs( MathF.IEEERemainder( angle.yaw - aim.yaw, 360 ) ) >= cone ||
				MathF.Abs( MathF.IEEERemainder( angle.pitch - aim.pitch, 360 ) ) >= cone ) return;
			selected = candidate;
			center = point;
			best = offset.LengthSquared;
		}
		foreach ( var n in Enemies )
			if ( n.IsValid() && n.Health > 0 ) Consider( n, n.WorldPosition + Vector3.Up * Height / 2 );
		foreach ( var other in controllers )
			if ( other != p && other.IsValid() && other.GetComponentInParent<IDamageable>() is { Health: > 0 } )
				Consider( other, other.WorldPosition + Vector3.Up * other.BodyHeight / 2 );
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( Eligible( npc ) ) Consider( npc, npc.GameObject.GetBounds().Center );
		if ( gun != 0 )
		{
			kit.current.ReportGunfire();
			if ( !p.IsValid() || !kit.current.IsValid() ) return;
			ReportShot( p.GameObject );
			PlayCue( gun == 1 ? 5 : gun == 2 ? 4 : 6, p.WorldPosition, weapon: kit.current );
			if ( selected.IsValid() )
			{
				var trace = Scene.Trace.Ray( eye, center ).IgnoreGameObjectHierarchy( p.GameObject ).WithoutTags( "trigger", "wolfdecor" ).Run();
				if ( trace.Hit && trace.GameObject != selected.GameObject &&
					trace.GameObject?.GetComponentInParent<IDamageable>() != selected.GetComponentInParent<IDamageable>() ) selected = null;
			}
		}
		// FinishBulletShot is a separate straight ray, even when the cone chose an actor.
		var impact = Scene.Trace.Ray( eye, eye + aim.Forward * range ).IgnoreGameObjectHierarchy( p.GameObject ).WithoutTags( "trigger", "wolfdecor" ).Run();
		if ( gun != 0 ) PlayerShot( p.GameObject, kit.current.Muzzle(), impact.EndPosition );
		if ( FinishBulletShot( p.GameObject, kit.current.GameObject, gun, aim.Forward, impact ) ) return;
		if ( !selected.IsValid() ) return;
		var enemy = selected as WolfEnemy;
		int distance = WeaponDistance( p.WorldPosition, selected.WorldPosition );
		int amount = Equipment.Damage( Simulation, gun, distance, enemy?.Actor.State is DosWorld.Mode.Stand or DosWorld.Mode.Path );
		if ( amount < 0 ) return;
		Simulation.Noise = true;
		var hit = new DamageInfo( amount, p.GameObject, kit.current.GameObject ) { Position = center };
		hit.Tags.Add( gun == 0 ? "slash" : "bullet" );
		if ( enemy.IsValid() ) enemy.SourceHit( amount, p.GameObject, hit );
		else selected.GetComponentInParent<IDamageable>()?.OnDamage( hit );
	}
}

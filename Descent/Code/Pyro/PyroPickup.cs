using System;

namespace Descent;

public sealed partial class PyroPickup : Component
{
	// POWERUP.H retail indices. Names are also the mounted menu entries.
	internal static readonly (int Id, string Title)[] Types = [
		(1,"Energy"), (2,"Shield Boost"), (3,"Laser Upgrade"), (10,"Concussion Missile"),
		(11,"Concussion Missiles x4"), (12,"Quad Lasers"), (13,"Vulcan Cannon"),
		(14,"Spreadfire Cannon"), (15,"Plasma Cannon"), (16,"Fusion Cannon"),
		(17,"Proximity Bombs x4"), (18,"Homing Missile"), (19,"Homing Missiles x4"),
		(20,"Smart Missile"), (21,"Mega Missile"), (22,"Vulcan Ammo"), (23,"Cloaking Device") ];
	[Property] public int Kind { get; set; }
	SpriteRenderer _sprite;
	int _frame = -1;
	internal bool Taken;
	[Sync( SyncFlags.FromHost )] public DescentLevel Level { get; internal set; }
	internal int LightSegment = -1;
	[Property] public int ObjectIndex { get; set; } = -1;
	[Property] public int InitialFrame { get; set; }
	[Property] public int InitialTime { get; set; }
	MineClip _phase;
	[Sync] private float AnimationStart { get; set; }
	internal float CollectionRadius => GetComponent<DescentDrop>().IsValid()
		? DescentDrop.RadiusFor( Kind ) : PyroGX.Data.Pickup( Kind ).Size * PolyModelLoader.UnitScale;

	protected override void OnStart()
	{
		if ( !IsProxy ) AnimationStart = Time.Now;
		if ( Application.IsHeadless || PyroGX.Data is not { } data ) return;
		int id = data.Pickup( Kind ).Clip;
		_sprite = DescentClip.CreateSprite( GameObject, id, CollectionRadius );
		if ( ObjectIndex >= 0 && _sprite.IsValid() )
		{
			_phase = new() { Frame = InitialFrame, Remaining = InitialTime };
			_sprite.Sprite = GameMount.Current.Frame( data.ClipFrame( id, InitialFrame ).Bitmap );
			_frame = InitialFrame;
		}
	}
	protected override void OnUpdate()
	{
		if ( !_sprite.IsValid() || PyroGX.Data is not { } data ) return;
		var id = data.Pickup( Kind ).Clip;
		var clip = data.ClipFrame( id, 0 );
		float interval = data.ClipFrameTime( id );
		if ( interval <= 0 || clip.Count <= 0 ) return;
		int frame;
		if ( ObjectIndex >= 0 )
		{
			int delta = _phase.Elapsed( Level.IsValid() ? Level.SimulationTicks : -1, Time.Delta );
			_phase.Advance( delta, (int)(interval * 65536), clip.Count );
			frame = _phase.Frame;
		}
		else frame = (int)(MathF.Max( 0, Time.Now - AnimationStart ) / interval) % clip.Count;
		if ( frame == _frame ) return;
		_frame = frame;
		_sprite.Sprite = GameMount.Current.Frame( data.ClipFrame( id, frame ).Bitmap );
	}
}

public sealed partial class PyroGX
{
	// GAMESEQ.C init_player_stats_new_ship. State survives a pilot change, never shared by two ships.
	[Sync] public float Energy { get; private set; } = 100;
	[Sync] public float Shields { get; private set; } = 100;
	[Sync] public int Vulcan { get; private set; }
	[Sync] public int Primary { get; private set; }
	[Sync] public int Secondary { get; private set; }
	[Sync] public int Missiles { get; private set; }
	[Sync] public int LaserLevel { get; private set; }
	[Sync] public bool Quad { get; private set; }
	int _owned = 1;
	readonly int[] _ammo = new int[5];
	static readonly int[] Caps = [20, 10, 10, 5, 5];

	void CollectAlong( Vector3 start, Vector3 end )
	{
		// Both hulls are moved outside rigid-body simulation. Sweep the two source radii.
		var delta = end - start;
		bool Touches( Vector3 center, float radius )
		{
			float t = delta.LengthSquared > 0 ? Math.Clamp( (center - start).Dot( delta ) / delta.LengthSquared, 0, 1 ) : 0;
			var closest = start + delta * t;
			if ( center.Distance( closest ) >= Radius + radius ) return false;
			return !Scene.Trace.Ray( closest, center ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit;
		}
		if ( _mineLevel.IsValid() && _mineLevel.HostagesOnBoard < _mineLevel.HostagesTotal )
			foreach ( var hostage in Scene.GetAllComponents<DescentHostage>() )
				if ( hostage.Level == _mineLevel && hostage.Active && !hostage.Rescued && Touches( hostage.WorldPosition, hostage.Radius ) )
				{
					_mineLevel.Rescue( hostage, this );
					MineMessage( 5 );
				}
		foreach ( var item in Scene.GetAllComponents<PyroPickup>() )
		{
			if ( item.Taken || !item.Active || (item.Level.IsValid() && item.Level != _mineLevel) ) continue;
			var pickup = Data.Pickup( item.Kind );
			if ( !Touches( item.WorldPosition, item.CollectionRadius ) ) continue;
			if ( !DescentDrop.Drops && item.GetComponent<DescentDrop>().IsValid() ) continue;
			if ( item.Kind is 4 or 5 or 6 )
			{
				if ( !item.Level.IsValid() || !_driver.GameObject.GetOrAddComponent<DescentKeys>().Collect( item.Level, item.Kind ) ) continue;
				MineMessage( item.Kind + 2 );
				if ( Connection.All.Count > 1 ) { DescentEffects.PlayGameSound( pickup.Sound, item.WorldPosition ); continue; }
			}
			else if ( item.Kind == 23 ? !DescentCloak.Collect( _driver.GameObject ) : !Take( item.Kind ) ) continue;
			item.Taken = true;
			DescentEffects.PlayGameSound( pickup.Sound, item.WorldPosition );
			item.GameObject.Destroy();
		}
	}

	// POWERUP.C do_powerup, WEAPON.C pick_up_primary/secondary/ammo.
	internal int ExtraLives { get; private set; }
	[Sync( SyncFlags.FromHost )] internal int HudKeys { get; private set; }
	float _invulnerableUntil;
	[Sync( SyncFlags.FromHost )] internal float HudInvulnerableUntil { get; private set; }
	internal float HudInvulnerability => HudInvulnerableUntil - Time.Now;
	bool Take( int id )
	{
		if ( id == 0 ) { ExtraLives++; return true; }
		if ( id == 25 )
		{
			if ( _invulnerableUntil > FlightTime ) return false;
			_invulnerableUntil = FlightTime + 30;
			HudInvulnerableUntil = Time.Now + 30;
			return true;
		}
		int boost = 3 * (6 - Difficulty);
		if ( id == 2 )
		{
			if ( Shields >= 200 ) return false;
			Shields = MathF.Min( 200, Shields + boost );
			return true;
		}
		if ( id == 3 && LaserLevel < 3 ) { LaserLevel++; return true; }
		if ( id == 12 && !Quad ) { Quad = true; return true; }
		if ( id is >= 13 and <= 16 )
		{
			int slot = id - 12;
			if ( (_owned & (1 << slot)) == 0 )
			{
				_owned |= 1 << slot;
				if ( slot == 1 ) Vulcan = Math.Min( 784, Vulcan + 196 );
				if ( slot > Primary ) SelectSlot( slot );
				return true;
			}
		}
		if ( id is 13 or 22 )
		{
			if ( Vulcan >= 784 ) return false;
			// POWERUP.C pick_up_vulcan_ammo restores the selected primary
			// after WEAPON.C applies its usual rearm delay.
			int previous = Primary;
			if ( Vulcan == 0 && Primary == 0 && (_owned & 2) != 0 ) SelectSlot( 1 );
			Primary = previous;
			Vulcan = Math.Min( 784, Vulcan + 98 );
			return true;
		}
		int missile = id switch { 10 or 11 => 0, 18 or 19 => 1, 17 => 2, 20 => 3, 21 => 4, _ => -1 };
		if ( missile >= 0 )
		{
			if ( _ammo[missile] >= Caps[missile] ) return false;
			_ammo[missile] = Math.Min( Caps[missile], _ammo[missile] + (id is 11 or 17 or 19 ? 4 : 1) );
			if ( missile != 2 && (missile > Secondary || _ammo[Secondary] == 0) ) SelectSlot( missile + 5 );
			Missiles = _ammo[Secondary];
			return true;
		}
		if ( id != 1 && Networking.IsActive && Connection.All.Count > 1 ) return false;
		if ( Energy >= 200 ) return false;
		Energy = MathF.Min( 200, Energy + boost );
		return true;
	}

	public override void OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost ) DamageShip( damage.Damage, damage.Attacker );
	}
	void DamageShip( float damage, GameObject attacker = null )
	{
		if ( FinishState != 0 ) return;
		if ( damage <= 0 || Shields < 0 || _invulnerableUntil > FlightTime || Data?.Ship is not { } ship ) return;
		Shields -= damage;
		if ( Shields >= 0 ) return;
		if ( SimulationOwner.IsValid() && SimulationOwner.BeginDeath( this ) )
		{
			SimulationOwner.RecordKill( this, attacker );
			return;
		}
		DescentEffects.PlayClip( ship.Explosion, WorldPosition, Radius );
		if ( GetOccupant() is { } pilot && pilot.IsValid() ) Eject( pilot );
		GameObject.Destroy();
	}
}

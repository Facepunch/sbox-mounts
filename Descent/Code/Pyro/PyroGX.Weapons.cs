using System;

namespace Descent;

public sealed partial class PyroGX
{
	// WEAPON.C uses 12 for Spreadfire costs, LASER.C actually fires projectile 20.
	static readonly int[] Costs = [0, 11, 12, 13, 14];
	static readonly int[] MissileIds = [8, 15, 16, 17, 18];
	float _primaryAt, _secondaryAt, _pulse;
	[Sync] public float Charge { get; private set; }
	bool _charging, _horizontal;
	int _launcher;

	void SelectSlot( int key, bool manual = false )
	{
		if ( (uint)key >= 10 ) return;
		if ( manual )
		{
			bool available = key < 5 ? (_owned & (1 << key)) != 0 && (key != 1 || Vulcan > 0) : _ammo[key - 5] > 0;
			bool same = key < 5 ? key == Primary : key - 5 == Secondary;
			if ( !available || same )
			{
				DescentEffects.PlayGameSound( available ? 155 : 156, WorldPosition );
				return;
			}
		}
		if ( key < 5 )
		{
			if ( (_owned & (1 << key)) == 0 || key == Primary ) return;
			DescentEffects.PlayGameSound( 153, WorldPosition );
			Primary = key;
			_charging = false;
			Charge = 0;
			_primaryAt = FlightTime + 1; // WEAPON.H REARM_TIME
		}
		else if ( Secondary != key - 5 && _ammo[key - 5] > 0 )
		{
			DescentEffects.PlayGameSound( 154, WorldPosition );
			Secondary = key - 5;
			Missiles = _ammo[Secondary];
			_secondaryAt = FlightTime + 1;
		}
	}

	bool Shoot( int id, int gun, Vector3 direction, float factor = 1 )
	{
		var w = Data.Weapons[id];
		var muzzle = WorldPosition + WorldRotation * Data.Ship.Guns[gun];
		float radius = DescentShot.Radius( w );
		float offset = w.Render == 2 ? Data.Models[w.Model].Radius * Scale : id == 16 ? 0 : radius;
		var pos = muzzle + direction * offset;
		var tr = Scene.Trace.Sphere( radius, WorldPosition, pos ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "descent_shot" ).Run();
		if ( tr.Hit || tr.StartedSolid ) return false;
		var velocity = direction * (w.Speed[Difficulty] * Scale);
		if ( id == 16 ) velocity = default; // restored SWEP deploys a stationary proximity bomb
		DescentShot.Launch( null, id, pos, velocity, null, false, this, _driver.GameObject, Difficulty, factor );
		if ( id != 16 ) DescentEffects.PlayClip( w.Flash, muzzle, w.FlashSize * Scale );
		return true;
	}

	// WEAPON.C player_has_weapon and auto_select_weapon compare the
	// undiscounted PIG cost. The difficulty discount only applies to firing.
	void AutoSelectPrimary()
	{
		for ( int n = 0; n < Costs.Length; n++ )
		{
			int i = (Primary + Costs.Length - n) % Costs.Length;
			if ( i == 4 || (_owned & (1 << i)) == 0 ) continue;
			var cost = Data.Cost( Costs[i] );
			if ( Vulcan < cost.Ammo || Energy < cost.Energy ) continue;
			if ( i != Primary ) SelectSlot( i );
			return;
		}
		SelectSlot( 0 );
	}

	void Weapons( float dt )
	{
		if ( _missile && FlightTime >= _secondaryAt && _ammo[Secondary] > 0 )
		{
			int id = MissileIds[Secondary];
			int gun = Secondary < 2 ? 4 + _launcher : 7;
			if ( Shoot( id, gun, WorldRotation.Forward ) )
			{
				if ( Secondary < 2 ) _launcher ^= 1;
				if ( id == 18 ) Recoil();
				DescentEffects.PlayGameSound( Data.Weapons[id].FireSound, WorldPosition );
				_secondaryAt = FlightTime + Data.Cost( id ).Wait;
				Missiles = --_ammo[Secondary];
				if ( Missiles == 0 && Secondary != 2 )
					SelectSlot( Secondary == 4 && _ammo[3] > 0 ? 8 : _ammo[1] > 0 ? 6 : 5 );
			}
		}
		_missile = false;
		if ( _charging ) { Fusion( dt ); return; }
		if ( !_fire || FlightTime < _primaryAt ) return;
		if ( Primary == 4 )
		{
			if ( Energy < 2 ) return;
			Energy -= 2;
			_charging = true;
			Charge = _pulse = 0;
			Fusion( dt );
			return;
		}
		var cost = Data.Cost( Costs[Primary] );
		float drain = cost.Energy * MathF.Min( 1, (Difficulty + 2) / 4f );
		if ( Energy < drain || Vulcan < cost.Ammo )
		{
			AutoSelectPrimary();
			return;
		}
		_primaryAt = FlightTime + cost.Wait;
		var f = WorldRotation.Forward;
		int weapon = Primary switch { 0 => LaserLevel, 2 => 20, _ => Costs[Primary] };
		bool fired;
		if ( Primary == 1 )
		{
			float Spread() => Game.Random.Float( -1f / 32, 1f / 32 );
			fired = Shoot( 11, 6, (f + WorldRotation.Right * Spread() + WorldRotation.Up * Spread()).Normal );
		}
		else if ( Primary == 2 )
		{
			var axis = (_horizontal ? WorldRotation.Right : WorldRotation.Up) / 16;
			_horizontal = !_horizontal;
			fired = Shoot( 20, 6, (f + axis).Normal ) | Shoot( 20, 6, (f - axis).Normal ) | Shoot( 20, 6, f );
		}
		else
		{
			bool four = Primary == 0 && Quad;
			float factor = four && weapon == 0 ? 0.75f : 1;
			fired = false;
			for ( int i = 0; i < (four ? 4 : 2); i++ ) fired |= Shoot( weapon, i, f, factor );
		}
		if ( !fired ) return;
		Energy -= drain;
		Vulcan -= cost.Ammo;
		// LASER.C switches on the last shot, before the next fire request.
		AutoSelectPrimary();
		DescentEffects.PlayGameSound( Data.Weapons[weapon].FireSound, WorldPosition );
	}


	// GAME.C Fusion warm-up, LASER.C Laser_create_new, restored weapon_descent_base.lua.
	void Fusion( float dt )
	{
		Charge += dt;
		Energy = MathF.Max( 0, Energy - dt );
		if ( _fire && Energy > 0 )
		{
			// GAME.C while waiting for the Fusion auto-fire deadline.
			_spin.x += Game.Random.Int( -16384, 16383 ) / 8 / (float)One;
			_spin.z += Game.Random.Int( -16384, 16383 ) / 8 / (float)One;
			_velocity += Vector3.Random.Normal * ((Charge > 2 ? Charge : 1) * 4 * Scale / Data.Ship.Mass);
			if ( FlightTime < _pulse ) return;
			_pulse = FlightTime + Game.Random.Float( 0.125f, 0.25f );
			DescentEffects.PlayGameSound( Charge > 2 ? 11 : 34, WorldPosition );
			if ( Charge > 2 ) DamageShip( Game.Random.Float( 0, 2 ) );
			return;
		}
		bool multi = Networking.IsActive && Connection.All.Count > 1;
		float cap = multi ? 2 : 4;
		float factor = (Charge <= cap ? 1 + Charge / 2 : cap) / (multi ? 2 : 1);
		_charging = false;
		Charge = 0;
		_primaryAt = FlightTime + Data.Cost( 14 ).Wait;
		if ( Shoot( 14, 0, WorldRotation.Forward, factor ) | Shoot( 14, 1, WorldRotation.Forward, factor ) )
		{
			Recoil();
			DescentEffects.PlayGameSound( Data.Weapons[14].FireSound, WorldPosition );
		}
	}
}

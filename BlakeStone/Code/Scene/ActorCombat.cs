using Sandbox;
using Sandbox.Npcs;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	Component pending, tracked, heldTarget, retained;
	bool shootMode;
	int repeats;
	double reaction, check, probe, stuck = -1;
	Vector3 checkpoint;

	static bool Alive( Component p ) => p.IsValid() && (p is BaseNpc npc ?
		BlakeWorld.Eligible( npc ) : p.GetComponentInParent<IDamageable>() is { Health: > 0 });

	internal static bool SourcePlayer( PlayerController player ) =>
		!NpcConVars.NoTarget && player.IsValid() && !player.Tags.Has( "notarget" ) && Alive( player );

	bool CanSee( Component player )
	{
		if ( World.Portable ) return VisiblePoint( player, out _ );
		var up = Vector3.Up * 32;
		var hit = Scene.Trace.Ray( WorldPosition + up, player.WorldPosition + up )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return BlakeWorld.HitTarget( hit, player );
	}

	int Area( Vector3 p ) => World.Areas.Number( BlakeWorld.Cell( p.x ), BlakeWorld.Cell( p.y ), out _ );

	bool? Linked( Component p )
	{
		if ( World.Portable || World.Areas == null || p is not PlayerController ) return null;
		var pos = p.WorldPosition - World.WorldPosition;
		if ( pos.z < -4 || pos.z >= Height || Position.z < -4 || Position.z >= Height ) return null;
		int area = Area( Position ), root = Area( pos );
		if ( (uint)area >= 45 || (uint)root >= 45 ) return null;
		return (World.Areas.Reachable( root ) & (1UL << area)) != 0;
	}

	Component FindEnemy( bool hearing )
	{
		if ( retaliation != null )
		{
			if ( !Alive( retaliation ) || retaliation is PlayerController attacker && !SourcePlayer( attacker ) ) retaliation = null;
			else if ( fighting && CanSee( retaliation ) ) return retaliation;
		}
		Component best = null;
		float distance = hearing ? float.PositiveInfinity : (Def.Range > 0 ? Def.Range : 700) * 2;
		if ( !NpcConVars.NoTarget )
			foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !Alive( p ) ) continue;
				float range = (p.WorldPosition - WorldPosition).Length;
				if ( range >= distance ) continue;
				if ( hearing )
				{
					if ( !(Linked( p ) ?? World.WithinNoiseRadius( WorldPosition )) ) continue;
				}
				else if ( !CanSee( p ) ) continue;
				best = p;
				distance = range;
			}
		if ( !hearing )
			foreach ( var npc in World.Foreign )
			{
				if ( !BlakeWorld.Eligible( npc ) ) continue;
				float range = (npc.WorldPosition - WorldPosition).Length;
				if ( range >= distance || !CanSee( npc ) ) continue;
				best = npc;
				distance = range;
			}
		return best;
	}

	Component Detect()
	{
		if ( friendly ) return null;
		if ( pending != null )
		{
			if ( Time.Now < reaction ) return null;
			var target = pending;
			pending = null;
			if ( !Alive( target ) ) return null;
			Alert();
			return target;
		}
		var candidate = !Ambush && World.NoiseActive ? FindEnemy( true ) : null;
		if ( !candidate.IsValid() )
		{
			candidate = FindEnemy( false );
			if ( !candidate.IsValid() || Linked( candidate ) == false ) return null;
			var d = (candidate.WorldPosition - WorldPosition).WithZ( 0 );
			if ( (Math.Abs( d.x ) >= 144 || Math.Abs( d.y ) >= 144) && Rotation.FromYaw( Yaw ).Forward.Dot( d ) < 0 ) return null;
		}
		pending = candidate;
		double tics = Def.WakeOnSight ? Math.Max( 0, Parameter ) * 60 : Kind switch
		{
			"rentacop" => Game.Random.Float( 1, 64 ),
			"scientist" => 2,
			"swat" or "proguard" or "liquid" => Game.Random.Float( 1, 43 ),
			_ => 1
		};
		reaction = Time.Now + tics / 70;
		return null;
	}

	void Melee( Component p )
	{
		int damage = (Roll() >> 3) | 1;
		World.PlayCue( Kind is "geneticguard" or "mutanthuman2" ? 57 : 56, WorldPosition );
		var d = p.WorldPosition - WorldPosition;
		if ( Math.Abs( d.x ) > 2 * Tile || Math.Abs( d.y ) > 2 * Tile || Roll() >= 220 ) return;
		if ( (p is not PlayerController || Catalogue || !Inside( p.WorldPosition ) || !Inside( WorldPosition )) && !Reachable( p ) ) return;
		if ( World.Skill == 0 ) damage >>= 2;
		if ( damage > 0 ) p.GetComponentInParent<IDamageable>().OnDamage(
			new DamageInfo( damage, GameObject, GameObject ) { Position = p.WorldPosition } );
	}

	void Burst( ActorSequence sequence, Component player )
	{
		int shots = sequence.Burst( Time.Now - Epoch, Def.FireOnExit, ref fired, out bool finished );
		for ( int i = 0; shots != 0; i++, shots >>= 1 )
		{
			if ( (shots & 1) == 0 || !Alive( player ) ) continue;
			var frame = sequence.Frames[i];
			int distance = BlakeWorld.Distance( Position, player.WorldPosition - World.WorldPosition );
			if ( frame.Melee || (frame.Projectile != null || Def.MeleeOnHit) && Def.CloseMelee && distance <= 1 )
			{
				Melee( player );
				if ( !IsValid || !World.IsValid() ) return;
				continue;
			}
			if ( frame.Projectile != null )
			{
				World.LaunchAlien( this, player, frame.Projectile );
				continue;
			}
			if ( !Catalogue && !World.SourceLine( WorldPosition, player.WorldPosition ) ) continue;
			if ( Def.Smart && !Catalogue )
			{
				if ( ammo <= 0 || !CanSee( player ) ) continue;
				ammo--;
			}
			Sound( Def.AttackSound );
			var aim = BlakeWorld.AimCenter( player );
			if ( World.Portable && !VisiblePoint( player, out aim ) ) continue;
			int damage = Turret.Hitscan( distance, Def.BetterShot, player is PlayerController pc && pc.Velocity.WithZ( 0 ).Length > 250, World.Skill == 0, Roll );
			World.Gunfire( Center, aim, Kind, frame.Muzzle );
			if ( damage > 0 && !World.VehicleBullet( this, player, damage ) ) player.GetComponentInParent<IDamageable>().OnDamage(
				new DamageInfo( damage, GameObject, GameObject ) { Position = player.WorldPosition } );
			if ( !IsValid || !World.IsValid() || State != "shoot" ) return;
		}
		if ( finished ) Enter( Kind == "liquid" ? "liquidstand" : player.IsValid() ? "chase" : "stand" );
	}

	bool Hold( Component p, int distance )
	{
		bool flying = distance <= 10 && p is not PlayerController { IsOnGround: true } &&
			!Scene.Trace.Ray( p.WorldPosition, p.WorldPosition - Vector3.Up * 96 )
				.IgnoreGameObjectHierarchy( p.GameObject ).WithoutTags( "trigger" ).Run().Hit;
		if ( !flying && !StuckChasing( p ) )
		{
			heldTarget = null;
			return false;
		}
		// ShouldHoldAndFight allows one movement attempt every ten seconds.
		if ( heldTarget != p )
		{
			heldTarget = p;
			probe = Time.Now;
		}
		else if ( Time.Now - probe >= 10 )
		{
			probe = Time.Now;
			return false;
		}
		return true;
	}

	bool StuckChasing( Component p )
	{
		if ( tracked != p )
		{
			tracked = p;
			checkpoint = Position;
			check = Time.Now;
			stuck = -1;
		}
		else if ( Time.Now - check >= 1 )
		{
			if ( (checkpoint - Position).Length >= 8 ) stuck = -1;
			else if ( stuck < 0 ) stuck = Time.Now;
			checkpoint = Position;
			check = Time.Now;
		}
		return stuck >= 0 && Time.Now - stuck >= 3;
	}

	static bool ShootChance( int distance, float dt ) => Roll() < (distance <= 1 ? 300 : dt * 70 * 16 / distance);

	bool Liquid( Component p, float dt )
	{
		if ( State == "rise" )
		{
			if ( Age >= 36 ) { fired = -1; Enter( "shoot" ); Relationships(); }
			return true;
		}
		if ( State == "sink" )
		{
			if ( Age >= 45 ) Enter( "chase" );
			return true;
		}
		if ( State is not ("chase" or "liquidstand") ) return false;
		bool alive = Alive( p );
		var pos = alive ? p.WorldPosition - World.WorldPosition : default;
		int dx = Math.Abs( Coord( Position.x ) - Coord( pos.x ) ), dy = Math.Abs( Coord( Position.y ) - Coord( pos.y ) );
		if ( State == "liquidstand" )
		{
			if ( Roll() < 80 && repeats < 5 )
			{
				repeats++;
				fired = -1;
				Enter( "shoot" );
			}
			else if ( !alive || dx > 1 || dy > 1 )
			{
				if ( !alive || !CanSee( p ) || Roll() < 40 || repeats == 5 )
				{
					repeats = 0;
					SetSolid( false );
					ReleaseIdentity();
					Enter( "sink" );
				}
			}
			else repeats = 0;
			return true;
		}
		if ( !alive ) return true;
		int distance = Math.Max( dx, dy );
		bool rise = distance < 6 && dx > 1 && dy > 1;
		if ( !rise && CanSee( p ) && ShootChance( distance, dt ) )
		{
			rise = (dx > 2 || dy > 2) && Roll() < 30;
			if ( !rise ) return true;
		}
		if ( rise ) { SetSolid( true ); Enter( "rise" ); }
		else Chase( pos - Position, dt );
		return true;
	}

	bool Combat( ActorSequence row, float dt )
	{
		var p = fighting ? FindEnemy( false ) : Detect();
		if ( Def.WakeOnSight ) return true;
		if ( Kind is "electroalien" or "liquid" )
		{
			if ( Alive( p ) ) retained = p;
			else if ( Alive( retained ) && !retained.Tags.Has( "notarget" ) ) p = retained;
			else retained = null;
		}
		if ( Alive( p ) )
		{
			path?.ClearTarget();
			memory = p.WorldPosition - World.WorldPosition;
			route?.Clear();
		}
		if ( State == "appear" )
		{
			if ( Age >= row.Duration ) Enter( "chase" );
			return true;
		}
		if ( Kind == "liquid" && Liquid( p, dt ) ) return true;
		if ( State is "shoot" or "melee" )
		{
			Burst( row, p );
			return true;
		}
		if ( !Alive( p ) )
		{
			if ( memory is not { } goal ) return false;
			if ( Follow( goal, dt ) )
			{
				memory = null;
				route?.Clear();
				Enter( "stand" );
			}
			return true;
		}
		int distance = BlakeWorld.Distance( Position, p.WorldPosition - World.WorldPosition );
		if ( Def.Smart && !Catalogue && SmartGoal() is { } retreat )
		{
			Follow( retreat, dt );
			return true;
		}
		if ( Kind == "electroalien" && State == "chase" && (int)(Age / 14) % 4 is 1 or 3 ) return true;
		bool visible = CanSee( p );
		if ( !visible && Def.ShootMode ) ShootMode.Change( ref shootMode, ref ammo, Roll() );
		if ( visible && Def.Explodes )
		{
			if ( Roll() < 192 ) Hit( new DamageInfo( 9999, p.GameObject, GameObject ) );
			return true;
		}
		if ( visible && (Def.ShootMode ? ShootMode.Step( ref shootMode, ref ammo, dt, Roll ) : ShootChance( distance, dt )) )
		{
			fired = -1;
			Enter( distance <= 1 && Def.States.ContainsKey( "melee" ) ? "melee" : "shoot" );
		}
		else if ( !visible || (p.WorldPosition - WorldPosition).Length > 80 && !Hold( p, distance ) )
		{
			Chase( p.WorldPosition - WorldPosition, dt );
		}
		return true;
	}
}

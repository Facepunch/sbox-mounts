using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class GallBoss
{
	// 6F1060. The PC increments the index before reading each interval.
	static readonly float[] shipIntervals = [ .4f, .2f, .6f, .5f, .8f, .2f, .4f, .64f, .3f ];
	Vector3 shipDock, shipSweepCenter, shipSweepSize;
	float shipHover, shipElapsed, shipReload, shipAlert, shipYaw, shipPitch;
	int shipInterval, shipTracking;
	[Sync( SyncFlags.FromHost )] float GunElevation { get; set; }
	[Sync( SyncFlags.FromHost )] float WingElevation { get; set; }

	void BeginShip()
	{
		// Mst1 arms the actor. Fett's separate reveal starts flight (463BB4).
		State = Standalone ? 0 : 10;
		shipDock = WorldPosition;
		if ( hatch.IsValid() )
		{
			State = 9;
			shipDock = hatch.Center - Vector3.Up * 32 * Unit;
			menuHome = hatch.Center;
		}
		shipReload = 5;
		if ( Standalone )
		{
			// Bound DATA15's twelve EShd cylinders in local space once.
			var min = source.Zones[0].Base;
			var max = min;
			foreach ( var zone in source.Zones )
			{
				var extent = new Vector3( zone.Radius, zone.Radius, 0 );
				var a = zone.Base - extent;
				var b = zone.Base + extent + Vector3.Up * zone.Height;
				min = new Vector3( Math.Min( min.x, a.x ), Math.Min( min.y, a.y ), Math.Min( min.z, a.z ) );
				max = new Vector3( Math.Max( max.x, b.x ), Math.Max( max.y, b.y ), Math.Max( max.z, b.z ) );
			}
			shipSweepCenter = (min + max) * (.5f * Unit);
			shipSweepSize = (max - min) * Unit;
		}
		shipYaw = Standalone ? WorldRotation.Yaw() : 0;
		shipPitch = Standalone ? 0 : 90;
		WorldRotation = Rotation.FromYaw( shipYaw ) * Rotation.FromRoll( shipPitch );
	}

	void ShipWake()
	{
		if ( Standalone || State != 10 ) return;
		// 456BBA. The Dfob position is reloaded before storing the dock.
		State = 9;
		shipDock = source.Start * Unit;
		WorldPosition = shipDock;
	}

	void HurtShip( float damage )
	{
		// 4635E3 and 463806 reset the delay and turn-rate boost.
		shipAlert = 5;
		shipTracking = 5;
	}

	NpcFx.Sequence debris;
	void KillShip()
	{
		State = 11;
		debris = new NpcFx.Sequence( false );
		NpcFx.SoundAt( this, 29, WorldPosition, Game.Random.Float( .25f, .75f ), 32000 );
		target = null;
	}

	void TickShip( float dt )
	{
		if ( State is 1 or 4 or 10 ) return;
		shipElapsed += dt;
		shipAlert -= dt;
		if ( State == 11 )
		{
			NpcFx.Destruction( this, WorldPosition, true );
			if ( debris?.Advance( this, WorldPosition + Vector3.Up * (10 * Unit) ) == false ) debris = null;
		}
		if ( State is 9 or 11 )
		{
			// 459F69 / 459FAC use the distance measured by 43EF20 before
			// movement (45BA37). +6DC is the arrival radius, not travel time.
			var goal = State == 9 ? shipDock + Vector3.Up * ((hatch.IsValid() ? 76 : 130) * Unit) : shipDock;
			if ( State == 11 && hatch.IsValid() && (WorldPosition - hatch.Center).WithZ( 0 ).Length > 4 * Unit )
			{
				var above = hatch.Center.WithZ( WorldPosition.z );
				WorldPosition += (above - WorldPosition).Normal * (15 * Unit * dt);
				return;
			}
			var path = goal - WorldPosition;
			if ( path.Length <= 10 * Unit )
			{
				if ( State == 11 ) { Finish(); return; }
				State = 0;
				shipHover = 0;
			}
			else
			{
				WorldPosition += path.Normal * (15 * Unit * dt);
				if ( State == 9 && target.IsValid() && !Standalone ) TurnShip( dt, true );
				return;
			}
		}
		if ( State != 0 ) return;
		if ( !target.IsValid() )
		{
			if ( Standalone )
			{
				var point = Destination();
				FlyMenuShip( point.z / Unit + 34, point - WorldPosition, dt );
				shipTracking = 5;
				TurnShip( dt, false, point );
			}
			return;
		}
		// 43EDD0 computes the full distance and horizontal alignment before
		// 459ED4 changes the altitude and 45FD70 advances the ship model.
		var delta = AimPoint - WorldPosition;
		float dot = WorldRotation.Left.WithZ( 0 ).Normal.Dot( delta.WithZ( 0 ).Normal );
		shipHover = Math.Min( 1, shipHover + dt * .05f );
		float height = target.WorldPosition.z / Unit + 25;
		if ( !Standalone ) height = Math.Clamp( height, 620, source.Max.z );
		height += shipHover * (20 + 3 * MathF.Sin( shipElapsed * MathF.PI * .5f )) - 15;
		if ( Standalone ) height = Math.Max( height, target.WorldPosition.z / Unit + 26 );
		// 4606B5 limits the rendered Z channel (pose +8) to 4 units/s.
		height = WorldPosition.z / Unit + Math.Clamp( height - WorldPosition.z / Unit, -4 * dt, 4 * dt );
		if ( Standalone ) FlyMenuShip( height, delta, dt );
		else
			WorldPosition = new Vector3( Math.Clamp( WorldPosition.x, source.Min.x * Unit, source.Max.x * Unit ),
				Math.Clamp( WorldPosition.y, source.Min.y * Unit, source.Max.y * Unit ), height * Unit );

		shipTracking = dot > .99939f ? 0 : Math.Min( 5, shipTracking + 1 );
		TurnShip( dt, false );
		// 46090D..4609CE. A blocked/out-of-range opportunity still uses up
		// its interval. 457060 rejects a rear aspect before the sight tests.
		if ( MathF.Abs( dot ) <= .8660254f && dot + 1 <= .866f ) return;
		shipReload -= dt;
		if ( shipReload > 0 ) return;
		shipInterval = (shipInterval + 1) % shipIntervals.Length;
		shipReload = shipIntervals[shipInterval];
		if ( dot < 0 || delta.Length >= 100 * Unit ) return;
		var foot = target.WorldPosition;
		if ( !ShipSight( 2 * AimPoint - foot ) && !ShipSight( foot ) ) return;

		// 4607B6, 4609D4. Aim around the local X axis of the turret at
		// (0,5,-20), then apply each barrel offset to that same transform.
		var turret = WorldRotation * Rotation.FromRoll( GunElevation );
		var pivot = WorldPosition + WorldRotation * ShipPivot;
		var end = pivot + turret.Left * (5 * Unit);
		var left = end - turret.Forward * (2 * Unit);
		var right = end + turret.Forward * (2 * Unit);
		bool first = !Standalone || MenuMuzzle( left );
		bool second = !Standalone || MenuMuzzle( right );
		if ( !first && !second ) return;
		// Let the original gun settle before correcting the two parallel
		// muzzle offsets. Retain the second barrel's cumulative spread.
		if ( Standalone && turret.Left.Dot( (AimPoint - pivot).Normal ) < .995f ) return;
		var axis = Standalone ? (AimPoint - left).Normal : turret.Left;
		var direction = first ? GallBolt( left, axis ) : axis;
		if ( second ) GallBolt( right, Standalone ? ((AimPoint - right).Normal + (direction - axis)).Normal : direction );
		NpcFx.SoundAt( this, 83, pivot, 1, 18000 );
	}

	bool ShipSight( Vector3 point )
	{
		var hit = Scene.Trace.Ray( WorldPosition, point ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return !hit.Hit && !hit.StartedSolid || ImperialTargets.BelongsTo( hit.GameObject, target );
	}

	static Vector3 ShipPivot => new Vector3( 0, 5, -20 ) * Unit;

	void TurnShip( float dt, bool rising, Vector3? waypoint = null )
	{
		var point = waypoint ?? AimPoint;
		float oldYaw = shipYaw, oldPitch = shipPitch;
		// 45D1F0 projects steering onto the current side and vertical axes.
		// At Jedi, 460325 waits five ticks before steering; 4605EF gives
		// 30 degrees/sec or three times that for five seconds after a hit.
		if ( rising || shipTracking >= 5 )
		{
			var goal = (point - WorldPosition).Normal;
			var facing = WorldRotation.Left;
			var side = new Vector3( facing.y, -facing.x, 0 ).Normal;
			if ( side.LengthSquared < .5f ) side = Rotation.FromYaw( shipYaw ).Forward;
			var up = side.Cross( facing ).Normal;
			float step = 2 * dt;
			float lateral = side.Dot( goal );
			// A menu spawn can start exactly facing away from its first enemy.
			if ( Standalone && MathF.Abs( lateral ) < .0001f && facing.Dot( goal ) < 0 ) lateral = 1;
			var steer = (facing + step * (side * lateral + up * (goal.z - facing.z))).Normal;
			float heading = MathF.Atan2( -steer.x, steer.y ) * (180 / MathF.PI);
			float turn = (heading - shipYaw + 540) % 360 - 180;
			float weight = shipAlert > 0 ? 1 : .5f;
			float limit = rising ? 3.75f * weight : (shipAlert > 0 ? 90 : 30) * dt;
			shipYaw = (shipYaw + Math.Clamp( turn * weight, -limit, limit ) + 540) % 360 - 180;
			float pitch = MathF.Asin( Math.Clamp( steer.z, -1, 1 ) ) * (180 / MathF.PI);
			float change = (pitch - shipPitch) * weight;
			if ( rising ) shipPitch += change;
		}
		// 460505 forces pitch to 20, then slews it by 5 degrees/s.
		if ( !rising ) shipPitch += Math.Clamp( 20 - shipPitch, -5 * dt, 5 * dt );
		var rotation = LevelData.Rig.Rotate( new Vector3( shipYaw, shipPitch, 0 ) );
		if ( Standalone && !ShipClear( WorldPosition, rotation ) )
		{
			shipYaw = oldYaw;
			shipPitch = oldPitch;
		}
		else WorldRotation = rotation;
		var aim = WorldRotation.Inverse * (point - WorldPosition) - ShipPivot;
		GunElevation = MathF.Atan2( aim.z, aim.y ) * (180 / MathF.PI);
		WingElevation = 90 - shipPitch;
	}

	bool ShipClear( Vector3 end, Rotation rotation )
	{
		var a = WorldPosition + WorldRotation * shipSweepCenter;
		var b = end + rotation * shipSweepCenter;
		var hit = Scene.Trace.Box( shipSweepSize, a, b ).Rotated( rotation )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return !hit.Hit && !hit.StartedSolid;
	}

	void FlyMenuShip( float height, Vector3 delta, float dt )
	{
		var planar = delta.WithZ( 0 );
		var forward = planar.Length > 1 ? planar.Normal : WorldRotation.Left.WithZ( 0 ).Normal;
		var lateral = Vector3.Cross( Vector3.Up, forward ) * side;
		var move = planar;
		if ( target.IsValid() )
		{
			// Leave room for the turret to depress. Keep range in three
			// dimensions, then orbit instead of parking at the firing limit.
			float reach = 88 * Unit;
			float radius = MathF.Sqrt( Math.Max( 0, reach * reach - delta.z * delta.z ) );
			radius = Math.Max( radius, 42 * Unit );
			move = forward * (planar.Length - radius);
			if ( Math.Abs( planar.Length - radius ) < 300 && shipElapsed % 8 < 4 )
				move += lateral * (shipAlert > 0 ? 180 : 100);
		}
		move = move.WithZ( Math.Clamp( height * Unit - WorldPosition.z, -4 * Unit, 4 * Unit ) );
		float speed = 15 * Unit;
		if ( diversion > 0 ) move = diversionPoint - WorldPosition;
		else if ( move.Length > 1 && !ShipClear( WorldPosition + move.Normal * Math.Min( 240, move.Length ), WorldRotation ) )
		{
			// Commit to one clear lane while passing an obstruction.
			for ( int i = 0; i < 6; i++ )
			{
				var offset = i switch
				{
					0 => Vector3.Up, 1 => lateral, 2 => -lateral, 3 => (lateral + Vector3.Up).Normal,
					4 => (-lateral + Vector3.Up).Normal, _ => -forward
				};
				if ( !ShipClear( WorldPosition + offset * 320, WorldRotation ) ) continue;
				if ( i is 2 or 4 ) side = -side;
				move = offset * 320;
				diversionPoint = WorldPosition + move;
				diversion = 1.8f;
				break;
			}
		}
		var end = WorldPosition + move * Math.Min( dt, speed * dt / Math.Max( 1, move.Length ) );
		if ( ShipClear( end, WorldRotation ) ) WorldPosition = end;
		else diversion = 0;
	}

	void PoseShip( float dt )
	{
		if ( joints == null ) return;
		bool parked = State is 1 or 10;
		joints[0].LocalPosition = parked ? Vector3.Zero : ShipPivot;
		joints[0].LocalRotation = Rotation.FromRoll( GunElevation );
		for ( int i = 1; i <= 2; ++i )
		{
			joints[i].LocalPosition = parked ? Vector3.Zero : Vector3.Right * Unit;
			joints[i].LocalRotation = Rotation.FromRoll( WingElevation );
		}
		// 460CB8..460D5D. The three exhaust cards use the engine bases,
		// translated another half unit aft, never the gun or wing rotations.
		for ( int i = 0; i < 3; ++i )
		{
			joints[4+i].LocalPosition = Vector3.Right * Unit;
			joints[8+i].LocalPosition = Vector3.Right * (1.5f * Unit);
			joints[8+i].Enabled = !parked && State != 4;
		}
	}
}

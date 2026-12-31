using Sandbox;
using System;
using Move = ShadowsOfTheEmpire.LevelData.Move;
using Rig = ShadowsOfTheEmpire.LevelData.Rig;

namespace ShadowsOfTheEmpire;

public sealed partial class GallBoss
{
	// PC 6F20B8, 6F2140. PC units throughout the flight solver. Do not
	// share 7BA8xx (the original single boss's scratch space) between actors.
	static readonly float[] FettReload = [ .15f, .2f, .3f, .35f, .2f, .1f, .3f, .12f, .25f ];
	static readonly Vector3[] Perches = [
		new(-127.39f,290.78f,620), new(-127.32f,263.02f,620), new(-152.81f,226.7f,668),
		new(-165.89f,226.94f,668), new(-223.35f,267.49f,652), new(-195.71f,316.64f,636),
		new(-152.81f,315.65f,636), new(-203.89f,226.94f,668), new(-222.6f,246.98f,652),
		new(-163.76f,315.31f,636), new(-126.33f,242.61f,620), new(-223.66f,293.88f,652),
		new(-178.69f,315.46f,636), new(-172.96f,227.52f,668)
	];

	[Sync( SyncFlags.FromHost )] int FettClip { get; set; }
	[Sync( SyncFlags.FromHost )] float FettFrame { get; set; }
	int fettTicks, fettAttack, fettBurst;
	float fettCooldown, fettStagger, fettIntro, fettHeight;
	Vector3 fettHeading, fettFrom, fettTo;
	float fettElapsed, fettDuration, fettApex;
	bool fettPerch;
	Vector3 FettPosition => WorldPosition / Unit;
	Vector3 FettEnemy => target.IsValid() ? target.WorldPosition / Unit : FettPosition;
	float FettRange => (FettEnemy - FettPosition).Length;
	float FettDot => WorldRotation.Left.Dot( (FettEnemy - FettPosition).Normal );
	float FettRoll() => Encounter.Roll();
	int FettCount( int min, int spread ) => (int)(min + spread * FettRoll());

	// 6F1E98. Two further BLND descriptors use the same tracks.
	static Move FettMove( int clip ) => clip switch
	{
		1 => Move.TakeOff, 2 => Move.Rise, 3 => Move.Fall, 4 => Move.Hover,
		5 or 12 or 13 => Move.Land, 6 => Move.Attack, 7 => Move.Missile,
		8 => Move.Flame, 9 => Move.Hurt, 10 => Move.HurtAir, 11 => Move.Die, _ => Move.Idle
	};

	void FettPlay( int clip )
	{
		FettClip = clip;
		FettFrame = 0;
	}

	float FettRate => FettClip switch { 6 => 25, 8 => 30, 11 => 20, 13 => 3, _ => 15 };
	bool FettWrap( float dt ) => FettFrame + dt * FettRate >= source.Rig.Heights[FettMove( FettClip )].Length - 1;

	void PoseFett( float dt )
	{
		if ( source?.Rig == null || joints == null ) return;
		var move = FettMove( FettClip );
		var path = source.Rig.Heights[move];
		var channel = source.Rig.Clips[move];
		float frame = Math.Clamp( FettFrame, 0, path.Length - 1 );
		// DATA15's character faces -Y. The flight/weapon basis aims along +Y.
		// Rotate the whole visual pose including animated root translation.
		var facing = Rotation.FromYaw( 180 );
		joints[0].LocalPosition = facing * Rig.Blend( path, frame );
		for ( int i = 0; i < joints.Length; i++ )
		{
			if ( channel[i] == null ) continue;
			var rotation = Rig.Rotate( Rig.BlendAngles( channel[i], frame ) );
			joints[i].LocalRotation = i == 0 ? facing * rotation : rotation;
		}
	}

	void FettAnimate( float dt )
	{
		int last = source.Rig.Heights[FettMove( FettClip )].Length - 1;
		if ( last == 0 ) return;
		FettFrame += dt * FettRate;
		if ( FettFrame < last ) return;
		if ( FettClip == 1 ) FettPlay( 2 );
		else if ( FettClip is 0 or 4 or 6 or 8 or 11 ) FettFrame %= last;
		else FettFrame = last;
	}

	// 45D1F0. Update once at chest height and again at the actual emitter.
	Vector3 FettAim( Vector3 from, float dt )
	{
		if ( !target.IsValid() ) return fettHeading;
		var goal = (AimPoint - from).Normal;
		var side = new Vector3( fettHeading.y, -fettHeading.x, 0 ).Normal;
		var up = Vector3.Cross( side, fettHeading ).Normal;
		float rate = 3 * Math.Min( dt, .1f );
		float yaw = fettHeading.x * goal.y - fettHeading.y * goal.x;
		if ( Standalone && MathF.Abs( yaw ) < .0001f && fettHeading.Dot( goal ) < 0 ) yaw = 1;
		fettHeading = (fettHeading + up * ((goal.z - fettHeading.z) * rate) - side * (yaw * rate)).Normal;
		return fettHeading;
	}

	bool FettClear( Vector3 from, Vector3 to )
	{
		var hit = Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).Run();
		return !hit.Hit || target.IsValid() && ImperialTargets.BelongsTo( hit.GameObject, target );
	}

	bool FettSight() => target.IsValid() && FettDot >= 0 &&
		FettClear( WorldPosition + WorldRotation.Up * (6 * Unit), AimPoint );

	// 45407B. Distance selects the ground attack. A hit reaction or altitude
	// above a half unit forces the blaster. The introduction forces a missile.
	void FettShoot()
	{
		float distance = FettRange;
		fettAttack = distance >= 50 && FettRoll() > .2f ? 2 : distance < 20 ? 1 : 0;
		if ( State == 6 || fettHeight > .5f ) fettAttack = 0;
		if ( fettIntro > 0 ) fettAttack = 2;
		State = 5;
		fettTicks = FettCount( 60, 30 );
		if ( fettAttack != 0 ) FettPlay( fettAttack == 1 ? 8 : 7 );
		else if ( fettHeight < 2.5f ) FettPlay( 6 );
		else if ( FettClip != 4 ) FettPlay( 4 );
	}

	// 45F166..45FAC5. Cooldown advances only in firing states. For the
	// ground blaster the interval is consumed even when the clip hasn't wrapped.
	void FettWeapons( float dt )
	{
		if ( !target.IsValid() ) return;
		bool ground = State == 5;
		bool flying = State is 9 or 13;
		if ( !ground && !flying && State != 12 ) return;
		if ( flying && FettClip != 4 ) return;
		if ( ground && fettAttack == 2 )
		{
			if ( FettFrame + 1 <= 12 ) return;
			var muzzle = WorldPosition + WorldRotation * new Vector3( 0, 3, 4 ) * Unit;
			if ( Standalone && !MenuMuzzle( muzzle ) ) return;
			FettAim( muzzle, dt );
			float pitch = 15 + (FettRoll() - 1) * 5;
			float dz = FettEnemy.z - muzzle.z / Unit;
			if ( dz > 20 ) pitch += 10;
			if ( dz < -20 ) pitch = 5;
			float yaw = fettIntro > 0 ? 0 : (FettRoll() - 1) * 20;
			var rotation = WorldRotation * Rotation.FromYaw( yaw ) * Rotation.FromRoll( fettIntro > 0 ? 15 : pitch );
			GallMissile( muzzle, rotation.Left, target );
			fettAttack = -1;
			return;
		}
		if ( FettDot <= .5f || ground && (fettAttack < 0 || MathF.Abs( FettEnemy.z - FettPosition.z ) > 50) ) return;
		if ( ground && fettAttack == 1 )
		{
			if ( !FettWrap( dt ) ) return;
			var muzzle = WorldPosition + WorldRotation * new Vector3( -1.5f, .5f, 4.5f ) * Unit;
			if ( Standalone && !MenuMuzzle( muzzle ) ) return;
			var shot = FettAim( muzzle, dt );
			var side = new Vector3( shot.y, -shot.x, 0 ).Normal;
			GallFlame( muzzle + (shot * 2 + side * 1.2f) * Unit, shot );
			FlameActive = true;
			return;
		}
		if ( (fettCooldown -= dt) > 0 ) return;
		fettBurst = (fettBurst + 1) % FettReload.Length;
		fettCooldown = FettReload[fettBurst];
		if ( ground && !FettWrap( dt ) ) return;
		var offset = ground && fettHeight < 2.5f ? new Vector3( -.5f, 2.5f, 4.5f ) : new Vector3( .5f, 2, 5 );
		var origin = WorldPosition + WorldRotation * offset * Unit;
		if ( Standalone && !MenuMuzzle( origin ) ) return;
		GallBolt( origin, FettAim( origin, dt ) );
	}

	// Gall traces from 8.5 above the candidate to 100 below. Keep a
	// missing floor distinct from the landing surface when planning a hop.
	bool FettFloor( Vector3 point, out Vector3 floor )
	{
		var trace = Scene.Trace.Ray( (point + Vector3.Up * 8.5f) * Unit, (point + Vector3.Down * 100) * Unit )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		floor = trace.Hit ? trace.EndPosition / Unit : point;
		return trace.Hit;
	}

	// 454B57 and 45ECA0. Match constant XY speed and the quadratic
	// passing through both endpoint heights with the specified apex.
	Vector3 FettPath( float t )
	{
		var p = fettFrom + (fettTo - fettFrom) * t;
		float up = MathF.Sqrt( MathF.Max( 0, fettApex - fettFrom.z ) );
		float down = MathF.Sqrt( MathF.Max( 0, fettApex - fettTo.z ) );
		float h = up - (up + down) * t;
		return p.WithZ( fettApex - h * h );
	}

	bool FettSweep( Vector3 from, Vector3 to )
	{
		var z = source.Zones[0];
		var size = new Vector3( z.Radius * 2, z.Radius * 2, z.Height );
		var center = z.Base + Vector3.Up * (z.Height / 2);
		var trace = Scene.Trace.Box( size * Unit, (from + center) * Unit, (to + center) * Unit )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		return !trace.Hit && !trace.StartedSolid;
	}

	bool FettPlan( Vector3 destination, int state )
	{
		fettFrom = FettPosition;
		fettTo = destination;
		fettElapsed = 0;
		float distance = (fettTo - fettFrom).WithZ( 0 ).Length;
		float high = Math.Max( fettFrom.z, fettTo.z );
		if ( state == 10 )
		{
			fettDuration = 4;
			fettApex = high + 20 + 10 * FettRoll() + distance * .1f;
		}
		else if ( state == 3 )
		{
			fettDuration = Math.Clamp( distance * .1f, 2, 4 );
			fettApex = high + 20 + 10 * FettRoll();
			if ( Math.Abs( fettTo.z - fettFrom.z ) > 30 ) fettApex += Math.Max( distance * .1f, 20 );
		}
		else
		{
			fettDuration = Math.Clamp( distance * .1f, 2, 6 );
			fettApex = high + 10 + 20 * FettRoll();
		}
		if ( Standalone )
		{
			var previous = fettFrom;
			for ( int i = 1; i <= 8; ++i )
			{
				var next = FettPath( i / 8f );
				if ( !FettSweep( previous, next ) ) return false;
				previous = next;
			}
		}
		State = state;
		return true;
	}

	void FettWait()
	{
		State = 8;
		fettTicks = fettIntro > 0 ? 60 : FettCount( 30, 30 );
	}

	void FettHop()
	{
		if ( Standalone ) { MenuHop(); return; }
		if ( !target.IsValid() ) { FettWait(); return; }
		var foe = FettEnemy;
		var here = FettPosition;
		var lo = source.Min;
		var hi = source.Max;
		var point = foe;
		bool found = false;
		float Spread() => (2 * FettRoll() - 1) * 10;
		if ( FettRoll() > .1f )
		{
			point += new Vector3( Spread(), Spread(), Spread() );
			if ( point.x < lo.x ) point.x = lo.x + FettRoll() * 10 - 5;
			if ( point.x > hi.x ) point.x = hi.x - (FettRoll() * 10 - 5);
			if ( point.y < lo.y ) point.y = lo.y + FettRoll() * 10 - 5;
			if ( point.y > hi.y ) point.y = hi.y - (FettRoll() * 10 - 5);
			if ( point.z < lo.z || foe.z - lo.z < 15 ) point.z = lo.z;
			if ( point.z > hi.z ) point.z = hi.z - Spread();
			found = (point - here).WithZ( 0 ).Length > 30;
		}
		else
		{
			for ( int i = 0; i < 5 && !found; i++ )
			{
				point = new Vector3( lo.x + (hi.x-lo.x) * FettRoll(), lo.y + (hi.y-lo.y) * FettRoll(),
					foe.z - lo.z > 20 ? foe.z + 2 * Spread() : lo.z );
				found = WorldRotation.Left.Dot( (point - here).WithZ( 0 ).Normal ) > 0;
				if ( (point - here).WithZ( 0 ).Length >= 30 ) break;
			}
		}

		// 454705 checks all fourteen perches, with a strict positive
		// index check at 454824. The fallback uses horizontal separation.
		float near = 10 + 10 * FettRoll();
		int closest = -1;
		for ( int i = 0; i < Perches.Length; i++ )
		{
			float distance = (Perches[i] - foe).Length;
			if ( distance >= near ) continue;
			near = distance;
			closest = i;
		}
		int Pick() => Math.Min( Perches.Length - 1, (int)(FettRoll() * Perches.Length) );
		if ( closest < 0 && FettRoll() > .95f && !found ) closest = Pick();
		fettPerch = false;
		if ( closest > 0 && (Perches[closest] - here).Length > 20 )
		{
			point = Perches[closest];
			fettPerch = found = true;
		}
		for ( int attempt = 0; attempt <= Perches.Length; ++attempt )
		{
			if ( !found || attempt > 0 )
			{
				point = Perches[Pick()];
				if ( (point - here).WithZ( 0 ).Length < 40 ) continue;
				fettPerch = true;
			}
			FettFloor( point, out var land );
			if ( !FettPlan( land, 9 ) ) continue;
			fettTicks = FettCount( 60, 60 );
			FettPlay( fettApex - here.z > 20 && FettClip != 4 ? 1 : 4 );
			return;
		}
		FettWait();
	}

	void BeginFett()
	{
		fettHeading = WorldRotation.Left;
		accumulatedDamage = 0;
		FettPlay( 0 );
		if ( Standalone ) { FettWait(); return; }
		fettIntro = 16;
		FettFloor( new Vector3( -190, 312, 596 ), out var landing );
		WorldRotation = Rotation.FromYaw( MathF.Atan2( FettPosition.x - landing.x, landing.y - FettPosition.y ) * (180 / MathF.PI) );
		FettPlan( landing, 10 );
		// 454C8F..4550C3 selects Boss during the campaign intro, after l05Boss.san.
		Encounter.GetComponent<GallMusic>()?.BeginBoss();
		fettTicks = 120;
	}

	// 463A21..463B4A evaluates the stagger roll before deducting this hit.
	void HurtFett( float damage )
	{
		if ( State is 1 or 3 or 4 or 6 or 10 || !target.IsValid() ) return;
		if ( accumulatedDamage >= 100 && State != 9 ) { FettHop(); return; }
		if ( State == 9 || fettStagger > 0 ) return;
		float threshold = HitPoints * (1.5f / 1000);
		if ( FettRoll() > threshold )
		{
			State = 6;
			NpcFx.SoundAt( this, 74, WorldPosition, 1, 32000 );
			fettStagger = 6;
			FettPlay( fettHeight < 2.5f ? 9 : 10 );
		}
		else if ( threshold * .5f > FettRoll() ) FettHop();
		else FettShoot();
	}

	void KillFett()
	{
		FettRelay();
		FettPlay( 11 );
		var end = ((source.Min + source.Max) * .5f).WithZ( source.Min.z - 20 );
		if ( hatch.IsValid() ) end = hatch.Center / Unit + Vector3.Up * .15f;
		else if ( Standalone ) FettFloor( FettPosition, out end );
		if ( !FettPlan( end, 3 ) )
		{
			State = 3;
			fettTo = fettFrom;
			fettApex = fettFrom.z;
		}
	}

	[Sync( SyncFlags.FromHost )] bool FlameActive { get; set; }
	NpcFx.Channel flameAudio;
	void StopFettSound()
	{
		if ( Networking.IsHost ) FlameActive = false;
		flameAudio.Stop();
	}

	void FettTravel( float dt )
	{
		fettElapsed += dt;
		float fraction = Math.Min( 1, fettElapsed / fettDuration );
		var next = fraction == 1 ? fettTo : FettPath( fraction );
		if ( Standalone && State != 3 && !FettSweep( FettPosition, next ) )
		{
			RecoverFlight();
			return;
		}
		WorldPosition = next * Unit;
		if ( State == 3 )
		{
			if ( hatch.IsValid() && fettElapsed >= fettDuration && (fettTo - hatch.Center / Unit).Length < 1 )
			{
				// Complete the PC crash arc at the lip, then descend inside
				// the aperture even when the flight began a long way away.
				WorldPosition -= Vector3.Up * ((fettElapsed - fettDuration) * 300);
				if ( fettElapsed > fettDuration + .55f ) Finish();
			}
			else if ( fettElapsed > fettDuration ) Finish();
			return;
		}
		if ( State == 9 && fettApex - next.z < .5f )
		{
			State = 13;
			fettTicks = 120;
			if ( FettClip != 4 ) FettPlay( 3 );
		}
		if ( State != 13 ) return;
		if ( FettFloor( next, out var floor ) ) fettHeight = next.z - floor.z;
		if ( fettElapsed <= fettDuration ) return;
		fettHeight = 0;
		if ( FettClip != 4 ) NpcFx.SoundAt( this, 16, WorldPosition, 1, 24000 );
		FettPlay( FettClip == 4 ? 12 : fettIntro > 0 ? 13 : 5 );
		if ( !target.IsValid() || FettRange > 50 || (Standalone && !FettSight()) ) FettWait();
		else FettShoot();
	}

	// One host step per PC counter tick (459750). The intro, flight
	// and Mort sequences can finish without a current attack target.
	void TickFett( float dt )
	{
		if ( State is 1 or 4 ) return;
		fettStagger -= dt;
		fettIntro -= dt;
		if ( State == 3 )
		{
			StopFettSound();
			FettAnimate( dt );
			FettTravel( dt );
			return;
		}
		bool active = target.IsValid();
		if ( Standalone && !active && State is not (9 or 13) )
		{
			if ( State != 8 ) { FettWait(); FettPlay( 0 ); }
			if ( --fettTicks <= 0 ) MenuHop();
		}
		if ( active && State != 10 )
		{
			FettAim( WorldPosition + Vector3.Up * (4 * Unit), dt );
			var flat = fettHeading.WithZ( 0 );
			if ( flat.LengthSquared > 0 )
			{
				float yaw = MathF.Atan2( -flat.x, flat.y ) * (180 / MathF.PI);
				float pitch = FettClip == 4 && !fettPerch
					? Math.Clamp( MathF.Asin( Math.Clamp( fettHeading.z, -1, 1 ) ) * (180 / MathF.PI), -30, 30 ) : 0;
				WorldRotation = Rotation.FromYaw( yaw ) * Rotation.FromRoll( pitch );
			}
		}
		switch ( State )
		{
			case 10:
				if ( --fettTicks == 0 )
				{
					FettPlay( 1 );
					State = 9;
				}
				break;
			case 9:
				if ( FettClip != 1 ) FettTravel( dt );
				break;
			case 13:
				FettTravel( dt );
				break;
			case 8 when active:
				if ( fettIntro is > 0 and < 1 ) FettShoot();
				else if ( --fettTicks <= 0 )
				{
					if ( Standalone && (FettRange > 100 || !FettSight()) ) MenuHop();
					else if ( !FettSight() ) FettWait();
					else if ( FettDot >= .5f ) FettShoot();
					else FettHop();
				}
				if ( State == 8 && FettWrap( dt ) ) FettPlay( 0 );
				break;
			case 0 when active:
				if ( --fettTicks <= 0 )
				{
					if ( FettRange <= 30 && FettDot >= .5f && FettSight() ) FettShoot();
					else FettHop();
				}
				else if ( FettRange >= 60 ) FettHop();
				break;
			case 5 when active:
				--fettTicks;
				if ( fettIntro < 0 && (fettTicks <= 0 || !FettSight() || FettRange > 100) ) FettHop();
				else if ( (fettTicks & 15) == 0 && fettAttack == 1 && FettRange > 15 )
				{
					State = 0;
					fettTicks = FettCount( 10, 20 );
				}
				break;
			case 6 when active:
				if ( FettWrap( dt ) )
				{
					if ( FettRoll() > HitPoints / 1000 ) FettHop();
					else if ( fettHeight < 2.5f ) FettShoot();
					else
					{
						State = 12;
						fettTicks = FettCount( 45, 45 );
						FettPlay( 4 );
					}
				}
				break;
			case 12 when active:
				if ( --fettTicks < 0 )
				{
					State = 0;
					fettTicks = FettCount( 10, 20 );
				}
				break;
		}
		if ( !active || State != 5 || fettAttack != 1 ) StopFettSound();
		if ( active ) FettWeapons( dt );
		FettAnimate( dt );
	}
}

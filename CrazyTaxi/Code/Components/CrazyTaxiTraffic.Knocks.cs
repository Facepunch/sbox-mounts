using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// Cars that have been run into. In the game every car is a body of its own all the time (FUN_004CCDF0; parked: FUN_004CD8A0,
/// FUN_004CD4F0); here one follows its road until something hits it, and then moves as the game's do until it's back on it.
/// Distances are in the game's units, speeds by the tick.
/// </summary>
public sealed partial class CrazyTaxiTraffic
{
	/// <summary>Gravity (0x005A0FE8), what's left of the speed (0x005A0FF8) and the turning (0x005A1060, 0x0059FD68) after a tick, and of a fall (0x005A08B0).</summary>
	const float Fall = 0.0735f, Drag = 0.9998f, TurnDrag = 0.997f, SpinDrag = 0.95f, Bounce = 0.3f;
	/// <summary>How much of a turn is seen: about its height (0x0059FFA8), and on its side (0x005A0350).</summary>
	const float SpinSeen = 8, RollSeen = 50;
	/// <summary>A car that's hit stands for three seconds (FUN_004CC0E0).</summary>
	const int Halted = 0xB4;
	/// <summary>From this turn on it may go over (0x005A0B44).</summary>
	const float Tips = 0.0015f;
	/// <summary>No blast gives a car more than this, some 320 miles an hour.</summary>
	const float Fastest = 25;

	/// <summary>Where a car that's been hit is going.</summary>
	sealed class Knocked
	{
		public Vector3 Velocity, Before;
		public float Spin, RollRate;
		/// <summary>How it leans, in radians, and how high that lifts it.</summary>
		public float Roll, Pitch, Lift, WasRoll, WasPitch, WasLift;
		/// <summary>The ground under it, where its shadow lies.</summary>
		public float Ground, WasGround;
		public Vector3 WasUp;
		public bool Tipping, OnSide;
		/// <summary>For how many ticks it still counts as on the ground.</summary>
		public int Contact = 10;
		public int Halt;
		/// <summary>For how long it hasn't got away, and whether it backs up for that.</summary>
		public int Patience;
		public bool Backing;
		/// <summary>For how many ticks it has lain still.</summary>
		public int Still;
		public bool Resting => Still > 30;
	}

	/// <summary>Something runs into a car, or pushes on.</summary>
	void Struck( Car car, bool trailer, Sandbox.Collision hit, bool first )
	{
		// The engine sees to one that has been thrown
		if ( car.Flight is not null ) { if ( first ) Crash( car, hit ); return; }
		if ( hit.Other.Body is not { MotionEnabled: true } body || !hit.Other.GameObject.IsValid() || hit.Other.GameObject.GetComponent<CrazyTaxiProp>().IsValid() ) return;
		// Someone on foot; who sits in something is below it
		if ( hit.Other.GameObject.GetComponentInParent<PlayerController>( true ).IsValid() ) return;
		if ( first ) Crash( car, hit );

		var normal = hit.Contact.Normal;
		// From what hit it to the car, on the level: the game's only have sides
		if ( MathF.Abs( normal.z ) > 0.7f ) return;
		var at = Conv.Game( hit.Contact.Point );
		var n = Conv.Game( normal ).WithY( 0 ).Normal;
		if ( Vector3.Dot( n, car.At + Forward( car.Yaw ) * car.Kind.Middle - at ) < 0 ) n = -n;
		float mass = car.Kind.Weight, other = body.Mass, given;
		if ( first )
		{
			// Several of its corners can say so at once
			if ( car.HitBy == body && car.HitAt == Time.Now ) return;
			(car.HitBy, car.HitAt) = (body, Time.Now);
			float closing = hit.Contact.NormalSpeed / Conv.Scale * TickLength;
			if ( closing <= 0 ) return;
			// The other's bounce is the taxi's
			float back = (car.Kind.Bounce + _data.TaxiBounce) * closing;
			given = back * other / (mass + other);
			// It has bounced as off a wall: it keeps what it would have against a car
			float keeps = closing - back * mass / (mass + other);
			var out_ = Conv.Direction( n );
			float has = Vector3.Dot( body.Velocity, out_ ), should = keeps / TickLength * Conv.Scale + Vector3.Dot( Conv.Position( Velocity( car ) ), out_ ) / TickLength;
			if ( has < should ) body.Velocity += out_ * (should - has);
			// The game's stops for whatever changes the taxi's speed by a twentieth of a unit (0x005A00D0)
			if ( given * mass / _data.TaxiWeight > 0.05f && !car.Parked ) Loosen( car ).Halt = Halted;
		}
		else
		{
			if ( car.HitBy == body && car.HitAt == Time.Now ) return;
			given = hit.Contact.Impulse / mass / Conv.Scale * TickLength;
		}
		// A light touch isn't enough to take it off its road
		if ( given <= (car.Knock is null ? 0.01f : 0.001f) ) return;
		Loosen( car );
		// A trailer's hit pushes the truck along
		if ( trailer ) car.Knock.Velocity += n * given;
		else
		{
			// The game's boxes meet halfway up what they share (FUN_0050F230), however high a corner touches first
			var bounds = body.GetBounds();
			float ground = car.At.y * Conv.Scale, low = ((bounds.Mins.z - ground) / Conv.Scale).Clamp( 0, car.Kind.High ), high = ((bounds.Maxs.z - ground) / Conv.Scale).Clamp( 0, car.Kind.High );
			Give( car, n, given, at.WithY( car.At.y + (low + high) / 2 ) );
		}
		car.Knock.Still = 0;
	}

	/// <summary>
	/// A blast or a shot: it gets the push s&box would give a free body as heavy as it. Some blasts only say how much they hurt;
	/// then it's worked out as s&box's do (RadiusDamage), but without their limit, as those can be far bigger.
	/// </summary>
	void Blown( Car car, bool trailer, DamageInfo damage )
	{
		if ( damage.Tags.Has( "impact" ) || !car.Body.IsValid() ) return;
		bool blast = damage.Tags.Has( "explosion" );
		if ( car.Flight is not null && !blast ) return;
		var kind = car.Kind;
		var middle = Conv.Position( car.At + Forward( car.Yaw ) * kind.Middle + new Vector3( 0, kind.High / 2, 0 ) );
		Vector3 push;
		if ( damage.Impulse is { } impulse ) push = impulse;
		else
		{
			if ( !blast || damage.Damage <= 0 ) return;
			var way = Conv.Game( middle - damage.Origin ).Normal;
			var (wide, high, along) = (kind.Wide * 2 * Conv.Scale, kind.High * Conv.Scale, kind.Long * 2 * Conv.Scale);
			float facing = MathF.Abs( Vector3.Dot( way, Side( car.Yaw ) ) ) * high * along + MathF.Abs( way.y ) * wide * along + MathF.Abs( Vector3.Dot( way, Forward( car.Yaw ) ) ) * wide * high;
			push = Conv.Direction( way ) * 75 * damage.Damage * 4 * MathF.Max( 1, facing / 2304 );
		}
		var speed = Conv.Game( push ) * TickLength / kind.Weight;
		float given = MathF.Min( speed.Length, Fastest );
		// Not for a bullet
		if ( !(given > 0.01f) ) return;
		var n = speed.Normal;
		// Where it says it got the car, if that's on it
		var at = Conv.Game( damage.Position );
		if ( at.Distance( car.At ) >= kind.Radius * 1.5f || at.y <= car.At.y + 1 ) at = Conv.Game( middle );
		if ( blast ) Launch( car, Conv.Position( n * given ) / TickLength, at );
		else Shove( car, n * given, at, trailer );
	}

	/// <summary>A push that only slides a car.</summary>
	void Shove( Car car, Vector3 push, Vector3 at, bool trailer = false )
	{
		Loosen( car );
		if ( !car.Parked ) car.Knock.Halt = Halted;
		float given = push.Length;
		var n = push.Normal;
		if ( trailer ) car.Knock.Velocity += n * given;
		else Give( car, n, given, at );
	}

	Knocked Loosen( Car car )
	{
		if ( car.Knock is null )
		{
			// It has been standing on what's drawn, not on its road's points
			float y = Conv.Game( car.Body.WorldPosition ).y;
			car.At = car.At.WithY( y );
			car.WasAt = car.WasAt.WithY( y );
			var velocity = Velocity( car );
			car.Knock = new Knocked { Velocity = velocity, Before = velocity, WasUp = car.Up, Ground = y, WasGround = y };
		}
		car.Knock.Still = 0;
		return car.Knock;
	}

	static Vector3 Velocity( Car car ) => car.Knock?.Velocity ?? (car.Parked ? Vector3.Zero : Forward( car.Yaw ) * car.Speed);

	/// <summary>
	/// A push at some place of a car (FUN_00510400): the further that's from the line through its middle, the more of it turns
	/// the car and the less moves it.
	/// </summary>
	static void Give( Car car, Vector3 n, float speed, Vector3 at )
	{
		var arm = at - car.At;
		float turned = MathF.Min( car.Kind.Rub / car.Kind.Radius * (arm - n * Vector3.Dot( arm, n )).Length, 1 );
		var push = n * speed * (1 - turned);
		car.Knock.Velocity += push;
		var turn = Vector3.Cross( arm, push ) * (turned / car.Kind.Weight);
		car.Knock.Spin += turn.y;
		car.Knock.RollRate += Vector3.Dot( turn, Forward( car.Yaw ) );
	}

	// --- Cars against cars (FUN_0050F690, FUN_00510400) ---------------------------------------------------------------

	void Collide()
	{
		for ( int i = 0; i < _cars.Count; i++ )
		{
			var a = _cars[i];
			if ( a.Knock is null ) continue;
			for ( int j = 0; j < _cars.Count; j++ )
			{
				var b = _cars[j];
				if ( i == j || b.Flight is not null || b.Knock is not null && (j < i || a.Knock.Resting && b.Knock.Resting) ) continue;
				float reach = a.Kind.Radius + b.Kind.Radius;
				if ( a.At.DistanceSquared( b.At ) >= reach * reach ) continue;
				var (one, two) = (Corners( a, b ), Corners( b, a ));
				if ( one is null && two is null ) continue;
				// Out of b towards a, and the other way round
				var (n, deep, at) = one is { } o && two is { } t
					? ((o.Out - t.Out).Normal, (o.Out * o.Deep - t.Out * t.Deep) * 0.5f, (o.At + t.At) * 0.5f)
					: one is { } only ? (only.Out, only.Out * only.Deep, only.At) : (-two.Value.Out, -two.Value.Out * two.Value.Deep, two.Value.At);
				float share = b.Kind.Weight / (a.Kind.Weight + b.Kind.Weight);
				float closing = Vector3.Dot( Velocity( b ) - Velocity( a ), n );
				if ( closing <= 0 && deep.Length < 0.5f ) continue;
				Loosen( a );
				Loosen( b );
				if ( closing > 0 )
				{
					float back = (a.Kind.Bounce + b.Kind.Bounce) * closing;
					Give( a, n, back * share, at );
					Give( b, -n, back * (1 - share), at );
				}
				a.At += deep * share;
				b.At -= deep * (1 - share);
			}
		}
	}

	/// <summary>The corners of one car that are in another (FUN_0050F230): their middle, which side they came in by and how deep.</summary>
	static (Vector3 At, Vector3 Out, float Deep)? Corners( Car of, Car on )
	{
		var (f, s) = (Forward( on.Yaw ), Side( on.Yaw ));
		var middle = on.At + f * on.Kind.Middle;
		var (of_, os) = (Forward( of.Yaw ), Side( of.Yaw ));
		var (wide, high, along) = (on.Kind.Wide, on.Kind.High, on.Kind.Long);
		Vector3 sum = default;
		int count = 0;
		for ( int i = 0; i < 8; i++ )
		{
			var corner = of.At + of_ * (of.Kind.Middle + ((i & 1) == 0 ? 1 : -1) * (of.Kind.Long - 2)) + os * (((i & 2) == 0 ? 1 : -1) * (of.Kind.Wide - 2));
			corner.y += (i & 4) == 0 ? 0 : of.Kind.High;
			corner -= middle;
			var local = new Vector3( Vector3.Dot( corner, s ), corner.y, Vector3.Dot( corner, f ) );
			if ( MathF.Abs( local.x ) > wide || MathF.Abs( local.z ) > along || local.y < -of.Kind.High || local.y > high + of.Kind.High ) continue;
			sum += local.WithY( local.y.Clamp( 0, high ) );
			count++;
		}
		if ( count == 0 || on.At.y > of.At.y + of.Kind.High || of.At.y > on.At.y + high ) return null;
		sum /= count;
		var start = of.At + of_ * of.Kind.Middle - middle;
		float x = Vector3.Dot( start, s ), z = Vector3.Dot( start, f );
		var way = new Vector3( sum.x - x, 0, sum.z - z );
		float part = float.MinValue;
		var side = Vector3.Zero;
		if ( way.x != 0 ) (part, side) = ((-MathF.Sign( way.x ) * wide - x) / way.x, new Vector3( -MathF.Sign( way.x ), 0, 0 ));
		if ( way.z != 0 && (-MathF.Sign( way.z ) * along - z) / way.z is var other && other > part ) (part, side) = (other, new Vector3( 0, 0, -MathF.Sign( way.z ) ));
		if ( part == float.MinValue ) return null;
		float deep = MathF.Max( (1 - part) * MathF.Abs( Vector3.Dot( way, side ) ), 0 );
		return (middle + s * sum.x + f * sum.z + new Vector3( 0, sum.y, 0 ), s * side.x + f * side.z, deep);
	}

	static Vector3 Side( float yaw ) => new( MathF.Cos( yaw ), 0, -MathF.Sin( yaw ) );

	// --- Moving --------------------------------------------------------------------------------------------------------

	/// <summary>A tick of a car that's been hit.</summary>
	void Slide( Car car )
	{
		var k = car.Knock;
		(car.WasAt, car.WasYaw) = (car.At, car.Yaw);
		(k.WasRoll, k.WasPitch, k.WasLift, k.WasUp, k.WasGround) = (k.Roll, k.Pitch, k.Lift, car.Up, k.Ground);
		if ( car.Parked && k.Resting ) return;

		var up = Conv.Game( car.Up ).Normal;
		var forward = Forward( car.Yaw );
		forward = (forward - up * Vector3.Dot( forward, up )).Normal;
		var side = Vector3.Cross( up, forward );

		k.Velocity.y -= Fall;
		if ( k.Contact > 0 )
		{
			k.Contact--;
			// It only steers and pulls while it isn't being turned
			if ( !car.Parked && !k.OnSide && k.Spin < 1e-5f )
			{
				car.Yaw += Vector3.Dot( k.Velocity, forward ) * MathF.Tan( car.Steer / Units ) / car.Kind.Wheelbase;
				k.Velocity += forward * car.Throttle;
			}
			Grip( car, k, forward, side );
		}
		k.Velocity *= Drag;
		car.At += k.Velocity;
		Walls( car, k );

		var (height, surface, ground) = _ground.Under( car.At, Above );
		if ( surface != -1 )
		{
			k.Ground = height;
			if ( car.At.y < height )
			{
				car.At.y = height;
				k.Velocity -= ground * (Vector3.Dot( k.Velocity, ground ) * (1 + Bounce));
				k.Contact = Math.Min( k.Contact + 5, 10 );
			}
			if ( k.Contact > 0 ) car.Up = Vector3.Lerp( car.Up, Conv.Direction( ground ), 0.35f ).Normal;
		}

		car.Yaw += k.Spin * SpinSeen;
		k.Spin *= SpinDrag * TurnDrag;

		// Its springs give way to what has changed its speed, the hit with it (FUN_0051C6E0)
		var gained = k.Velocity - k.Before;
		k.Before = k.Velocity;
		k.Pitch = ((k.Pitch - Vector3.Dot( gained, forward ) * 0.02f) * 0.85f).Clamp( -0x200 / Units, 0x200 / Units );
		if ( !k.Tipping )
		{
			k.Roll = ((k.Roll + Vector3.Dot( gained, side ) * 0.1f) * 0.85f).Clamp( -0x400 / Units, 0x400 / Units );
			k.Tipping = MathF.Abs( k.RollRate ) > Tips;
			k.Lift = 0;
		}
		else Tip( car, k, surface == -1 ? float.MinValue : height );
		k.RollRate *= TurnDrag;

		car.Speed = Vector3.Dot( k.Velocity, forward );
		car.Rolled += car.Speed * 0.2f;
		bool still = k.Contact > 0 && k.Velocity.WithY( 0 ).Length < 0.01f && MathF.Abs( k.Spin ) < 1e-5f && (!k.Tipping || k.RollRate == 0);
		k.Still = still ? k.Still + 1 : 0;
		if ( !car.Parked ) Settled( car, k, surface == -1 ? float.NaN : height );
	}

	/// <summary>What the tyres hold of a car's speed (FUN_0051B220): little along it, most of it sideways, but no more than a tenth of a unit once it skids.</summary>
	static void Grip( Car car, Knocked k, Vector3 forward, Vector3 side )
	{
		float along = Vector3.Dot( k.Velocity, forward ), across = Vector3.Dot( k.Velocity, side ), speed = MathF.Sqrt( along * along + across * across );
		if ( speed <= 0 ) return;
		float brake = car.Parked ? 0.01f : car.Brake, takeAlong = 0, takeAcross = 0, rub = 0.015f;
		if ( k.OnSide )
		{
			// On its side or its roof it only scrapes along
			rub = 0.05f;
			if ( MathF.Abs( k.RollRate ) < 1e-8f && speed < 0.4f ) { (takeAlong, takeAcross) = (along, across); along = across = 0; }
		}
		else
		{
			if ( speed < 0.01f || brake != 0 && speed <= brake ) { (takeAlong, takeAcross) = (along, across); along = across = 0; }
			else if ( brake != 0 ) (takeAlong, takeAcross) = (along / speed * brake, across / speed * brake);
			float slip = MathF.Abs( across );
			if ( slip < (car.Kind.Mass >= 5000 ? 1 : 0.5f) ) takeAcross += across * 0.9f;
			else takeAcross += MathF.Min( slip * 0.4f, 0.1f ) * MathF.Sign( across );
		}
		k.Velocity -= forward * (takeAlong + rub * along) + side * (takeAcross + rub * across);
	}

	/// <summary>
	/// Going over (FUN_0051AAE0): it falls back onto its wheels, or onto its side or its roof once it's past 67 degrees, and stays there.
	/// </summary>
	void Tip( Car car, Knocked k, float height )
	{
		float Off( float to ) => Wrap( to - k.Roll );
		float turned = MathF.Abs( Wrap( k.Roll ) ) * Units;
		float to = turned < 0x3000 ? 0 : turned < 0x4800 ? MathF.Sign( Wrap( k.Roll ) ) * MathF.PI / 2 : MathF.PI;
		k.OnSide = to != 0;
		float was = Off( to );
		if ( MathF.Abs( k.RollRate ) < 1e-5f && MathF.Abs( was ) * Units < 0x400 )
		{
			k.Roll = to;
			k.RollRate = 0;
			if ( to == 0 ) { k.Tipping = k.OnSide = false; k.Lift = 0; }
			return;
		}
		k.Roll += k.RollRate * RollSeen;
		float now = Off( to );
		// How far its lowest corner would be in the ground
		float lowest = 0;
		var (sin, cos) = (MathF.Sin( k.Roll ), MathF.Cos( k.Roll ));
		for ( int i = 0; i < 4; i++ ) lowest = MathF.Min( lowest, ((i & 1) == 0 ? 1 : -1) * car.Kind.Wide * sin + ((i & 2) == 0 ? 0 : car.Kind.High) * cos );
		float into = height - (car.At.y + lowest);
		if ( into <= 0 ) { k.RollRate *= 0.98f; return; }
		k.Lift = into;
		if ( MathF.Sign( now ) == MathF.Sign( was ) ) k.RollRate += MathF.Sign( was ) * car.Kind.Mass * 1e-8f;
		else if ( MathF.Abs( k.RollRate ) < 1e-4f ) k.RollRate = 0;
		else
		{
			k.RollRate *= Bounce;
			if ( !Scene.IsEditor ) Effects.Play( Scene, _data.Tumbles[Math.Min( (int)(MathF.Abs( k.RollRate ) * 8000), 6 )], Conv.Position( car.At ) );
		}
	}

	/// <summary>Out of the walls, and off them (FUN_0050DD40, FUN_0050D380).</summary>
	void Walls( Car car, Knocked k )
	{
		var kind = car.Kind;
		if ( k.Velocity.WithY( 0 ).LengthSquared < 1e-6f ) return;
		const float Low = 5;
		var middle = Forward( car.Yaw ) * kind.Middle + new Vector3( 0, (Low + kind.High) / 2, 0 );
		var facing = Conv.Direction( Forward( car.Yaw ) );
		var turned = Rotation.LookAt( facing - car.Up * Vector3.Dot( facing, car.Up ), car.Up );
		var hit = Scene.Trace.Box( new Vector3( kind.Long * 2, kind.Wide * 2, kind.High - Low ) * Conv.Scale, Conv.Position( car.WasAt + middle ), Conv.Position( car.At + middle ) )
			.Rotated( turned ).WithTag( "crazytaxi_ground" ).Run();
		if ( !hit.Hit || hit.StartedSolid || MathF.Abs( hit.Normal.z ) > 0.7f ) return;
		var n = Conv.Game( hit.Normal ).WithY( 0 ).Normal;
		// Along it rather than through it
		var rest = car.At - car.WasAt;
		rest *= 1 - hit.Fraction;
		car.At -= n * MathF.Min( Vector3.Dot( rest, n ), 0 ) - n * 0.05f;
		float into = Vector3.Dot( k.Velocity, n );
		if ( into >= 0 ) return;
		var back = n * -(1 + kind.Bounce * 0.2f) * into;
		var arm = (Conv.Game( hit.HitPosition ) - car.At).WithY( 0 );
		if ( arm.Length < 0.01f ) { k.Velocity += back; return; }
		var line = arm.Normal;
		var straight = line * Vector3.Dot( back, line );
		var across = back - straight;
		float share = MathF.Min( kind.Rub / kind.Radius * (arm - n * Vector3.Dot( arm, n )).Length, 1 );
		k.Spin += share / kind.Weight * Vector3.Cross( arm, across ).y;
		k.Velocity += straight + across * (1 - share);
	}

	/// <summary>Back to following its road, once it drives on that as if nothing had happened.</summary>
	void Settled( Car car, Knocked k, float height )
	{
		if ( k.Halt > 0 || k.Tipping || k.Contact == 0 || k.Backing || car.Speed < 0 || float.IsNaN( height ) || MathF.Abs( k.Spin ) > 1e-4f || MathF.Abs( k.Roll ) > 0.01f ) return;
		var road = _data.Roads[car.Road];
		var from = road.Points[car.Point];
		var way = (Place( Along( car.Road, car.Point + 1, (car.State & State.Fork) != 0 ) ) - from).WithY( 0 ).Normal;
		var off = car.At - from;
		if ( MathF.Abs( off.y ) > 4 || (off - way * Vector3.Dot( off, way )).WithY( 0 ).Length > 3 || Vector3.Dot( way, Forward( car.Yaw ) ) < 0.98f ) return;
		car.Height = Conv.Position( car.At ).z;
		car.Knock = null;
		car.Stood = false;
		if ( car.Bodies[0].Shadow is { } shadow ) shadow.LocalTransform = global::Transform.Zero;
	}

	/// <summary>What a car that's been hit wants to do about something it can't get past (FUN_004CC0E0): after two seconds it backs up for two.</summary>
	static bool BacksUp( Car car )
	{
		var k = car.Knock;
		if ( k.Backing )
		{
			if ( k.Patience == 0 ) { k.Backing = false; k.Patience = -Halted; }
			k.Patience--;
			return true;
		}
		if ( MathF.Abs( car.Speed ) >= 2 * car.Throttle ) k.Patience -= MathF.Sign( k.Patience );
		else k.Patience++;
		k.Backing = k.Patience > 0x78;
		return false;
	}

	/// <summary>Stands a car that's been hit where it is, leaning as it does.</summary>
	void PutKnocked( Car car, float part )
	{
		var k = car.Knock;
		var at = Vector3.Lerp( car.WasAt, car.At, part );
		float roll = k.WasRoll + Wrap( k.Roll - k.WasRoll ) * part, pitch = k.WasPitch + (k.Pitch - k.WasPitch) * part;
		var flat = Conv.Position( at.WithY( k.WasGround + (k.Ground - k.WasGround) * part ) );
		at.y += k.WasLift + (k.Lift - k.WasLift) * part;
		var up = Vector3.Lerp( k.WasUp, car.Up, part ).Normal;
		Place( car.Body, Conv.Position( at ), car.WasYaw + (car.Yaw - car.WasYaw) * part, up );
		car.Body.WorldRotation *= Rotation.FromAxis( Vector3.Backward, roll * 180 / MathF.PI ) * Rotation.FromAxis( Vector3.Right, pitch * 180 / MathF.PI );
		if ( car.Bodies[0].Shadow is { } shadow ) Place( shadow.GameObject, flat, car.WasYaw + (car.Yaw - car.WasYaw) * part, up );
		if ( car.Trailer is not null )
		{
			float yaw = car.WasYaw + (car.Yaw - car.WasYaw) * part, turned = car.WasTrailerYaw + Wrap( car.TrailerYaw - car.WasTrailerYaw ) * part;
			if ( float.IsNaN( car.TrailerHeight ) ) (car.TrailerHeight, car.TrailerLift) = (Conv.Position( car.At ).z, 0);
			Stand( car.Trailer, Hitch( at, yaw ) - Forward( turned ) * TrailerLength, turned, true, ref car.TrailerHeight, ref car.TrailerLift, ref car.TrailerUp );
		}
		var wheels = Rotation.FromPitch( -(car.Rolled % (2 * MathF.PI)) * 180 / MathF.PI );
		foreach ( var (wheel, _) in car.Wheels ) wheel.LocalRotation = wheels;
		Lights( car );
	}
}

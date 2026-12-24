using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// Cars in a blast, which the game has none of. One becomes a body of the engine's own, so that whatever pushes those throws
/// it as well, and is one until it has come to rest: on its wheels near a road it drives on, else it stays there as a wreck.
/// </summary>
public sealed partial class CrazyTaxiTraffic
{
	/// <summary>How much of a blast's push goes up, next to what goes along.</summary>
	const float Rise = 0.4f;
	/// <summary>A push weaker than this (a tick's units, some 6 miles an hour) only slides a car.</summary>
	const float Throws = 0.5f;
	/// <summary>How far from a road a car that has landed still makes for it.</summary>
	const float Returns = 60;

	/// <summary>How long a wreck lies there before it may go, in ticks.</summary>
	const int Cleared = 1800;

	/// <summary>A car that has been thrown.</summary>
	sealed class Flight
	{
		/// <summary>The car, and its trailer if it has one, with how fast each was before the blast.</summary>
		public readonly List<(Rigidbody Body, Vector3 Before)> Bodies = new();
		/// <summary>What the blast gives it if whatever made it doesn't push bodies itself, and for how many ticks that's awaited.</summary>
		public Vector3 Push, At;
		public int Wait;
		/// <summary>For how many ticks it has lain still.</summary>
		public int Still;
		public bool Wreck;
		/// <summary>What it blocks, by road and point.</summary>
		public readonly List<(int Road, int Point)> Blocks = new();
	}

	/// <summary>Lets the engine have a car, from its place and as fast as it's going.</summary>
	void Launch( Car car, Vector3 push, Vector3 at )
	{
		if ( car.Flight is null )
		{
			car.Flight = new Flight();
			var velocity = Conv.Position( Velocity( car ) ) / TickLength;
			for ( int i = 0; i < car.Bodies.Count; i++ )
			{
				var solid = car.Bodies[i].Solid;
				solid.Enabled = true;
				var body = solid.GameObject.AddComponent<Rigidbody>( false );
				body.MassOverride = car.Kind.Weight;
				// Fast enough to be through a wall within a step
				body.EnhancedCcd = true;
				body.EnableImpactDamage = false;
				body.Enabled = true;
				body.Velocity = velocity;
				car.Flight.Bodies.Add( (body, velocity) );
			}
			car.Knock = null;
		}
		else
			for ( int i = 0; i < car.Flight.Bodies.Count; i++ )
				if ( car.Flight.Bodies[i].Body is { } body && body.IsValid() ) car.Flight.Bodies[i] = (body, body.Velocity);
		(car.Flight.Push, car.Flight.At, car.Flight.Wait, car.Flight.Still) = (push, at, 2, 0);
	}

	/// <summary>A tick of a car that has been thrown.</summary>
	void Fly( Car car )
	{
		var flight = car.Flight;
		var body = flight.Bodies[0].Body;
		if ( !body.IsValid() ) return;
		if ( flight.Wait > 0 && --flight.Wait == 0 && !Thrown( car ) ) return;

		var facing = Conv.Game( -body.WorldRotation.Forward );
		car.At = car.WasAt = Conv.Game( body.WorldPosition );
		if ( facing.WithY( 0 ).Length > 0.1f ) car.Yaw = car.WasYaw = MathF.Atan2( facing.x, facing.z );
		car.Up = body.WorldRotation.Up;
		car.Speed = 0;
		car.Brake = 0;

		// The traffic stops for it
		if ( (_ticks + car.Turn) % 20 == 0 && (flight.Still < 40 || flight.Blocks.Count == 0) )
		{
			flight.Blocks.Clear();
			float reach = car.Kind.Radius + 5;
			for ( int r = _data.First; r < _data.End; r++ )
			{
				var road = _data.Roads[r];
				int k = Nearest( road, car.At );
				if ( road.Points[k].DistanceSquared( car.At ) < reach * reach ) flight.Blocks.Add( (r, k) );
			}
		}

		flight.Still = body.Velocity.Length < 8 && body.AngularVelocity.Length < 0.2f ? flight.Still + 1 : 0;
		if ( flight.Still >= Halted && !flight.Wreck ) Land( car );
		else if ( flight.Wreck && car.Lot < 0 ) car.Still++;
	}

	/// <summary>Whether a blast throws a car, now that it's known if it has pushed the body itself. A weak one gives it back.</summary>
	bool Thrown( Car car )
	{
		var flight = car.Flight;
		bool pushed = false;
		foreach ( var (body, before) in flight.Bodies )
			// Gravity alone is less
			pushed |= body.IsValid() && (body.Velocity - before).WithZ( 0 ).Length > 20;
		var push = Conv.Game( flight.Push ) * TickLength;
		if ( !pushed && push.Length < Throws && flight.Bodies[0].Body.WorldRotation.Up.z > 0.9f && !flight.Wreck )
		{
			Ground( car );
			Shove( car, push, flight.At );
			return false;
		}
		foreach ( var (body, before) in flight.Bodies )
		{
			if ( !body.IsValid() ) continue;
			body.Sleeping = false;
			if ( !pushed ) body.Velocity += (flight.Push.Normal + Vector3.Up * Rise).Normal * flight.Push.Length;
			// It goes over away from the blast: the more, the faster it's thrown
			var gained = (body.Velocity - before).WithZ( 0 );
			if ( gained.Length > 1 ) body.AngularVelocity += Vector3.Cross( Vector3.Up, gained.Normal ) * MathF.Min( gained.Length / 400, 5 ) + Vector3.Up * ((Random() & 0xFF) / 128f - 1);
		}
		return true;
	}

	/// <summary>It has come to rest: back to its road, or a wreck.</summary>
	void Land( Car car )
	{
		var flight = car.Flight;
		if ( !car.Parked && car.Trailer is null && car.Up.z > 0.9f )
		{
			var (road, point, near) = (-1, 0, Returns * Returns);
			for ( int r = _data.First; r < _data.End; r++ )
			{
				int k = Nearest( _data.Roads[r], car.At );
				float far = _data.Roads[r].Points[k].DistanceSquared( car.At );
				// Not where the road ends
				if ( far < near && k + 8 < _data.Roads[r].Points.Length ) (road, point, near) = (r, k, far);
			}
			if ( road >= 0 )
			{
				(car.Road, car.Point, car.State, car.Lane, car.Still) = (road, point, 0, 0, 0);
				car.Target = Place( Along( road, point + 3, false ) );
				Ground( car );
				Loosen( car ).Halt = 1;
				return;
			}
		}
		// It lies there for a while, and then until nobody's looking
		flight.Wreck = true;
		car.Still = Stuck - Cleared;
		car.Leaves = false;
	}

	/// <summary>Takes a car back from the engine, where it is.</summary>
	void Ground( Car car )
	{
		foreach ( var (body, _) in car.Flight.Bodies ) if ( body.IsValid() ) body.Destroy();
		car.Flight = null;
		car.Height = Conv.Position( car.At ).z;
		car.TrailerHeight = float.NaN;
		car.Stood = false;
	}

	/// <summary>The shadow of a car that has been thrown: flat on the ground, for as long as that's near.</summary>
	void PutFlying( Car car, bool near )
	{
		foreach ( var (solid, shadow) in car.Bodies )
		{
			if ( !solid.IsValid() || shadow is null ) continue;
			var at = Conv.Game( solid.WorldPosition );
			var (height, surface, up) = _ground.Under( at, Above );
			shadow.Seen = near && surface != -1 && MathF.Abs( at.y - height ) < 100;
			if ( !shadow.Seen ) continue;
			var facing = Conv.Game( -solid.WorldRotation.Forward );
			Place( shadow.GameObject, Conv.Position( at.WithY( height ) ), MathF.Atan2( facing.x, facing.z ), Conv.Direction( up ) );
		}
	}
}

using Sandbox.Npcs;

namespace IWEngine.CallOfDuty;

// How it moves, on the host
public sealed partial class Vehicle
{
	const float ReverseShare = 0.5f, BrakeShare = 1.6f, RollShare = 0.7f, Droop = 22, Steepest = 0.55f;
	/// <summary>How fast a car has to be to turn as well as it can.</summary>
	const float SteerSpeed = 220;
	const float RunOverSpeed = 90, ImpactSpeed = 120, HeightStrength = 11, MostLift = 420, TurnStrength = 9;

	/// <summary>What someone in it wants.</summary>
	internal struct Order
	{
		/// <summary>Forward and left, up to 1.</summary>
		public Vector2 Move;
		/// <summary>Where to shoot.</summary>
		public Vector3 Point;
		public bool Fires, FiresOther;
		public TimeSince Age;
	}

	readonly Order[] _orders = new Order[4];
	/// <summary>Along the ground, forward or below zero for back.</summary>
	[Sync( SyncFlags.FromHost )] internal float Speed { get; private set; }
	[Sync( SyncFlags.FromHost )] float Steer { get; set; }
	float _turning, _lean, _leanSide, _wasSpeed;
	bool _isGrounded;
	TimeSince _sinceGround = 0;
	readonly Dictionary<GameObject, TimeSince> _runOver = [];

	/// <summary>What a player in it wants right now.</summary>
	[Rpc.Host( NetFlags.Unreliable )]
	internal void Wish( int seat, Vector2 move, Vector3 point, bool fires, bool firesOther )
	{
		if ( Seats.ElementAtOrDefault( seat ) is not { IsOccupied: true } place || place.GetOccupant() is not { } player || Rpc.Caller != player.Network.Owner ) return;
		Take( seat, move, point, fires, firesOther );
	}

	/// <summary>The same for soldiers who aren't players.</summary>
	internal void Take( int seat, Vector2 move, Vector3 point, bool fires, bool firesOther )
	{
		if ( seat >= 0 && seat < _orders.Length && !point.IsNaN && !move.IsNaN ) _orders[seat] = new() { Move = new( Math.Clamp( move.x, -1, 1 ), Math.Clamp( move.y, -1, 1 ) ), Point = point, Fires = fires, FiresOther = firesOther, Age = 0 };
	}

	/// <summary>What the one in a seat wants, or nothing when nobody said for a while.</summary>
	Order OrderOf( SeatKind kind )
	{
		int number = Array.FindIndex( Seats, x => x.IsValid() && x.Kind == kind );
		return number < 0 || !Seats[number].IsOccupied || _orders[number].Age > 0.5f || Match.IsFrozen ? default : _orders[number];
	}

	void Drive( VehicleKind kind )
	{
		var (file, order, delta) = (kind.File, OrderOf( SeatKind.Driver ), Time.Delta);
		var (forward, up) = (WorldRotation.Forward, WorldRotation.Up);
		var ground = FeelGround( file );
		_isGrounded = ground is not null;
		// Whatever stopped it also counts
		float real = Vector3.Dot( Body.Velocity, forward );
		if ( _isGrounded && MathF.Abs( real ) < MathF.Abs( _wasSpeed ) - ImpactSpeed ) Bump( MathF.Abs( _wasSpeed ) - MathF.Abs( real ) );
		if ( MathF.Abs( real ) < MathF.Abs( Speed ) && _sinceSpawn > 0.5f ) Speed = MathX.Lerp( Speed, real, 0.5f );

		if ( ground is not { } plane )
		{
			Body.GravityScale = 1;
			_wasSpeed = Speed = real;
			_turning = 0;
			if ( _sinceGround < 0.25f ) return;
			// Back onto its wheels, also when it lies on its side
			var tip = up.Cross( Vector3.Up );
			if ( tip.Length < 0.01f && up.z < 0 ) tip = forward;
			bool lies = up.z < 0.75f && Body.Velocity.Length < 60;
			if ( lies ) Body.Velocity += Vector3.Up * 900 * delta;
			Body.AngularVelocity = Vector3.Lerp( Body.AngularVelocity, tip.Normal * MathF.Min( Vector3.GetAngle( up, Vector3.Up ).DegreeToRadian() * 3, lies ? 2.5f : 1.2f ), MathF.Min( 1, delta * 6 ) );
			return;
		}
		_sinceGround = 0;
		if ( !Driver.IsValid() && MathF.Abs( Speed ) < 1 && Body.Sleeping ) return;

		float top = order.Move.x < 0 ? file.TopSpeed * ReverseShare : file.TopSpeed, wanted = order.Move.x * top;
		// Hills slow it down
		if ( wanted != 0 && forward.z * MathF.Sign( wanted ) > 0.1f ) wanted *= Math.Clamp( 1.25f - MathF.Abs( forward.z ) * 1.6f, 0.25f, 1 );
		float push = wanted == 0 ? file.Acceleration * RollShare : MathF.Sign( wanted ) != MathF.Sign( Speed ) && MathF.Abs( Speed ) > 5 ? file.Acceleration * BrakeShare : file.Acceleration * MathX.Lerp( 1, 0.35f, Math.Clamp( MathF.Abs( Speed ) / MathF.Max( 1, top ), 0, 1 ) );
		float before = Speed;
		Speed = Speed.Approach( wanted, push * delta );

		Steer = Steer.Approach( order.Move.y, delta * 5 );
		float turn = file.Steers ? Steer * file.TurnRate * Math.Clamp( Speed / SteerSpeed, -1, 1 ) : order.Move.y * file.TurnRate;
		_turning = _turning.Approach( turn, MathF.Max( file.TurnAcceleration, 40 ) * (file.Steers ? 4 : 2) * delta );

		// Lean back when it starts and to the outside in turns
		float gain = Math.Clamp( (Speed - before) / MathF.Max( 0.001f, file.Acceleration * delta ), -1, 1 );
		_lean = _lean.LerpTo( -gain * file.LeanForward, MathF.Min( 1, delta * 5 ) );
		_leanSide = _leanSide.LerpTo( Math.Clamp( _turning * Speed / MathF.Max( 1, file.TurnRate * file.TopSpeed ), -1, 1 ) * file.LeanSide, MathF.Min( 1, delta * 5 ) );

		Body.GravityScale = 0;
		var along = (forward - plane.Normal * Vector3.Dot( forward, plane.Normal )).Normal;
		float rise = Math.Clamp( Vector3.Dot( plane.At - WorldPosition, plane.Normal ) * HeightStrength, -MostLift, MostLift );
		var side = plane.Normal.Cross( along );
		float slide = Vector3.Dot( Body.Velocity, side ) * (file.Steers ? MathF.Exp( -delta * 9 ) : 0);
		Body.Velocity = along * Speed + side * slide + plane.Normal * rise;

		var level = Rotation.LookAt( along, plane.Normal ) * Rotation.From( _lean, 0, _leanSide );
		var off = level * WorldRotation.Inverse;
		if ( off.w < 0 ) off = new Rotation( -off.x, -off.y, -off.z, -off.w );
		var axis = new Vector3( off.x, off.y, off.z );
		float angle = 2 * MathF.Atan2( axis.Length, off.w );
		Body.AngularVelocity = (axis.Length > 0.0001f ? axis.Normal * MathF.Min( angle * TurnStrength, 4 ) : Vector3.Zero) + plane.Normal * _turning.DegreeToRadian();
		_wasSpeed = Speed;
		if ( MathF.Abs( Speed ) > RunOverSpeed ) RunOver( kind );
	}

	/// <summary>The ground under its corners, or null when it's in the air.</summary>
	(Vector3 At, Vector3 Normal)? FeelGround( Formats.VehicleFile file )
	{
		float front = file.Front * 0.72f, back = -file.Back * 0.72f, side = file.Steers ? 32 : 46, above = file.StepHeight + 6;
		// Further down when it drives, so that it doesn't leave the ground at every bump
		float below = _isGrounded ? Droop + MathF.Abs( Speed ) * 0.04f : 6;
		Span<Vector3> at = stackalloc Vector3[4];
		int found = 0;
		for ( int i = 0; i < 4; i++ )
		{
			var corner = new Vector3( i < 2 ? front : back, i % 2 == 0 ? side : -side, 0 );
			var (from, to) = (WorldTransform.PointToWorld( corner.WithZ( above ) ), WorldTransform.PointToWorld( corner.WithZ( -below ) ));
			var hit = Scene.Trace.Ray( from, to ).Radius( 4 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().WithoutTags( "trigger", "player", "npc", "playercontroller", "projectile", Tag, EnemySoldier.PassableTag ).Run();
			bool stands = hit.Hit && !hit.StartedSolid && hit.Normal.z > Steepest;
			if ( stands ) found++;
			at[i] = stands ? hit.EndPosition - WorldRotation.Up * 4 : WorldTransform.PointToWorld( corner.WithZ( -MathF.Min( below, 8 ) ) );
		}
		if ( found < 2 ) return null;
		var (ahead, across) = ((at[0] + at[1] - at[2] - at[3]) / 2, (at[0] + at[2] - at[1] - at[3]) / 2);
		var normal = ahead.Cross( across ).Normal;
		if ( normal.z < Steepest ) return null;
		// Its middle isn't right between the corners
		var middle = (at[0] + at[1] + at[2] + at[3]) / 4;
		return (middle - ahead.Normal * (front + back) / 2, normal);
	}

	void Bump( float hard )
	{
		if ( _sinceImpact < 0.7f ) return;
		_sinceImpact = 0;
		ShowBump( WorldTransform.PointToWorld( new Vector3( _wasSpeed > 0 ? Kind.File.Front : -Kind.File.Back, 0, 40 ) ), Math.Clamp( hard / 400, 0.4f, 1 ) );
	}

	/// <summary>Whoever is in the way gets hurt.</summary>
	void RunOver( VehicleKind kind )
	{
		foreach ( var old in _runOver.Where( x => !x.Key.IsValid() || x.Value > 0.6f ).Select( x => x.Key ).ToArray() ) _runOver.Remove( old );
		float ahead = 16 + MathF.Abs( Speed ) * 0.06f, width = kind.IsTank ? 74 : 54;
		foreach ( var person in Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ) ).ToArray() )
		{
			var at = WorldTransform.PointToLocal( person.WorldPosition );
			if ( MathF.Abs( at.y ) > width || at.z is < -70 or > 60 || (Speed > 0 ? at.x < 20 || at.x > kind.File.Front + ahead : at.x > -20 || at.x < -kind.File.Back - ahead) ) continue;
			if ( _runOver.ContainsKey( person ) || SeatOf( person ).IsValid() || !BaseNpc.IsLiveTarget( person ) || Spares( person ) ) continue;
			_runOver[person] = 0;
			var damage = new DamageInfo { Damage = MathF.Max( kind.File.Number( "collisionDamage", 100 ), 100 ) * Math.Clamp( MathF.Abs( Speed ) / 200, 0.5f, 1.5f ), Attacker = Driver.IsValid() ? Driver : GameObject, Weapon = GameObject, Origin = WorldPosition, Position = person.WorldPosition + Vector3.Up * 40, Impulse = (WorldRotation.Forward * MathF.Sign( Speed ) + Vector3.Up * 0.4f) * 14000 };
			damage.Tags.Add( "vehicle" );
			ShowHitPerson( person.WorldPosition + Vector3.Up * 40 );
			person.GetComponent<IDamageable>()?.OnDamage( damage );
		}
	}

	/// <summary>Whether it's about to drive over someone.</summary>
	internal bool ComesAt( Vector3 place )
	{
		if ( IsWreck || MathF.Abs( Speed ) < 60 ) return false;
		var at = WorldTransform.PointToLocal( place );
		return MathF.Abs( at.y ) < 110 && MathF.Abs( at.z ) < 120 && at.x * MathF.Sign( Speed ) is > 0 and var far && far < 160 + MathF.Abs( Speed ) * 1.4f;
	}
}

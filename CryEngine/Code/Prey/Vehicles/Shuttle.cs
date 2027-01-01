using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

namespace Prey.Vehicles;

/// <summary>
/// A TranStar shuttle that flies. The host moves it, going by what the one in the pilot's chair wants, and everybody sees it where the host
/// has it. Without a hand on the controls it hangs where it is, and without a pilot it goes down by itself and lies on its belly.
/// </summary>
[Title( "TranStar Shuttle" ), Category( "Prey" ), Icon( "rocket" )]
public sealed class Shuttle : Component
{
	/// <summary>In metres a second: ahead, with the boost, back, and up or down.</summary>
	const float Cruise = 28, Fast = 60, Astern = 10, Rise = 10;

	/// <summary>In metres a second, each second: how it gains speed, with the boost, and how it loses it.</summary>
	const float Gains = 8, GainsFast = 14, Brakes = 10;

	/// <summary>How fast it turns at most, and how soon it does, in radians.</summary>
	const float Turns = 0.75f, TurnsBy = 1.4f;

	/// <summary>How far down it looks for something to land on, in metres.</summary>
	const float Far = 400;

	/// <summary>What of its underside is closest to the ground, in its metres.</summary>
	static readonly Vector3[] Feet = new (float X, float Y, float Z)[] { (-2.8f, -9, -0.31f), (2.8f, -9, -0.31f), (-2.8f, -0.8f, -0.31f), (2.8f, -0.8f, -0.31f), (0, -18, -0.27f), (0, 10, 0.09f), (-2.8f, -17.5f, 0.2f), (2.8f, -17.5f, 0.2f) }
		.Select( x => ShuttleSource.At( x.X, x.Y, x.Z ).Position ).ToArray();

	/// <summary>It has been moved out of the way of whoever spawned it.</summary>
	[Property] public bool Placed { get; set; }

	/// <summary>Whether the door in its side is open.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Open { get; set; }

	/// <summary>It lies on something, with its engines all but off.</summary>
	[Sync( SyncFlags.FromHost )] public bool Landed { get; private set; } = true;

	/// <summary>How hard its engines work: nothing without a pilot, 1 at full speed and up to 2 with the boost.</summary>
	[Sync( SyncFlags.FromHost )] public float Engines { get; private set; }

	/// <summary>How high it is above what's below it, in metres. It counts no further than 400.</summary>
	[Sync( SyncFlags.FromHost )] public float Height { get; private set; }

	/// <summary>How fast it goes, in metres a second.</summary>
	[Sync( SyncFlags.FromHost )] public float Speed { get; private set; }

	/// <summary>There's no up or down where it is.</summary>
	[Sync( SyncFlags.FromHost )] public bool Weightless { get; private set; }

	/// <summary>Whether it's all there on this machine.</summary>
	public bool Ready { get; private set; }

	/// <summary>The one who flies it.</summary>
	public PlayerController Pilot => Seats.FirstOrDefault( x => x.Flies )?.GetOccupant();

	/// <summary>Its seats, the pilot's first.</summary>
	public ShuttleSeat[] Seats => seats ??= GetComponentsInChildren<ShuttleSeat>( true ).OrderBy( x => x.Number ).ToArray();
	ShuttleSeat[] seats;

	Rigidbody body;
	ShuttleLooks looks;

	// What's wanted of it: ahead, to the left and up, from -1 to 1, and which way its nose is to go
	Vector3 move;
	bool boost;
	Rotation aim;
	TimeSince asked = 10;
	TimeUntil byItself = 0;

	/// <summary>It still has to go down after somebody has left it in the air.</summary>
	bool returning;
	Vector3 given;
	float against;

	/// <summary>Whether it's anywhere on the station that has no gravity, and how long ago it looked.</summary>
	bool floats;
	TimeSince looked = 10;

	protected override void OnStart()
	{
		body = GetComponent<Rigidbody>();
		aim = WorldRotation;
		_ = Load();
		if ( Networking.IsHost && !IsProxy && !Placed )
		{
			Place();
			Placed = true;
		}
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { Shuttle: { } source } )
			return;
		var model = await Model.LoadAsync( ShuttleModel.Uri );
		await GameTask.MainThread();
		if ( !IsValid || model is not { IsError: false } )
			return;
		GetComponent<ModelRenderer>().Model = model;
		GetComponent<ModelCollider>().Model = model;
		foreach ( var door in GetComponentsInChildren<ShuttleDoor>( true ) )
			door.Dress( source );
		Ready = true;
		if ( !IsProxy && body.IsValid() )
			body.Gravity = true;
	}

	// ---- Where it goes when it's spawned

	/// <summary>
	/// It's longer than most rooms, so it goes a good way off from whoever wants it, with its door to them, and onto something level that
	/// holds up all of it. Where there's no such place before them, it's looked for further away and to their sides.
	/// </summary>
	void Place()
	{
		if ( Spawner() is not { } who )
			return;
		var from = who.WorldPosition;
		var ahead = (WorldPosition - from).WithZ( 0 );
		ahead = ahead.Length < 40 ? who.EyeAngles.WithPitch( 0 ).Forward : ahead.Normal;
		float first = MathF.Max( (WorldPosition - from).WithZ( 0 ).Length, 17 * Space.Metre );
		var size = new BBox( ShuttleSource.At( -12.8f, -20.4f, 0.4f ).Position, ShuttleSource.At( 12.8f, 18, 10.4f ).Position );
		float floor = WorldPosition.z;
		(Vector3 At, Rotation Turn)? roomy = null;
		foreach ( float aside in new[] { 0f, 30, -30, 60, -60, 100, -100 } )
		{
			var away = Rotation.FromYaw( aside ) * ahead;
			var turn = Facing( away );
			var box = BBox.FromPoints( size.Corners.Select( x => turn * x ) );
			foreach ( float further in new[] { 0f, 8, 16, 28 } )
			{
				foreach ( float up in new[] { 0f, 1.5f, 4, 9 } )
				{
					var at = (from + away * (first + further * Space.Metre)).WithZ( floor + up * Space.Metre );
					if ( !Fits( at ) )
						continue;
					roomy ??= (at, turn);
					if ( Level( at, turn ) is not { } ground || !Fits( at.WithZ( ground ) ) )
						continue;
					Go( at.WithZ( ground ), turn );
					return;
				}
			}

			bool Fits( Vector3 at )
			{
				var hit = Scene.Trace.Box( box, at, at + Vector3.Up ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run();
				return !hit.Hit && !hit.StartedSolid;
			}
		}
		// Out in space there's nothing below it at all. And without any room near them it's where they wanted it, but never around them
		var (last, facing) = roomy ?? ((from + ahead * first).WithZ( floor ), Facing( ahead ));
		Go( last, facing );

		// Its right side is to them, and its middle is a little behind its door
		Rotation Facing( Vector3 away ) => Rotation.LookAt( Vector3.Cross( Vector3.Up, -away ).Normal, Vector3.Up );

		// How high it would lie there, or null where it would tip over
		float? Level( Vector3 at, Rotation turn )
		{
			float low = float.MaxValue, high = float.MinValue;
			foreach ( var foot in Feet )
			{
				var over = at + turn * foot;
				var hit = Scene.Trace.Ray( over + Vector3.Up * 40, over + Vector3.Down * 60 * Space.Metre ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player" ).Run();
				if ( !hit.Hit )
					return null;
				(low, high) = (MathF.Min( low, hit.EndPosition.z ), MathF.Max( high, hit.EndPosition.z ));
			}
			return high - low > 0.5f * Space.Metre ? null : high + 0.35f * Space.Metre;
		}

		void Go( Vector3 at, Rotation to )
		{
			(WorldPosition, WorldRotation, aim) = (at, to, to);
			Transform.ClearInterpolation();
		}
	}

	/// <summary>The sandbox notes who has spawned something. Elsewhere it's whoever is nearest.</summary>
	PlayerController Spawner()
	{
		var all = Scene.GetAllComponents<PlayerController>().ToArray();
		foreach ( var its in Components.GetAll( FindMode.EverythingInSelf ).Where( x => x.GetType().Name == "Ownable" ) )
		{
			if ( TypeLibrary.GetType( its.GetType() )?.GetProperty( "Owner" )?.GetValue( its ) is Connection owner && all.FirstOrDefault( x => x.Network.Owner == owner ) is { } found )
				return found;
		}
		return all.MinBy( x => x.WorldPosition.Distance( WorldPosition ) );
	}

	// ---- Getting in

	/// <summary>Whether a place is in one of its rooms.</summary>
	public bool Inside( Vector3 at ) => Inside( WorldTransform, at );

	static bool Inside( Transform where, Vector3 at )
	{
		var its = where.PointToLocal( at ) / Space.Metre;
		return its.x is > -14.5f and < 14.2f && MathF.Abs( its.y ) < (its.x < -4 ? 5.2f : 3.55f) && its.z is > 1.1f and < 5.6f;
	}

	/// <summary>Seats a player in the first free seat, which is the pilot's when nobody has that. Host only.</summary>
	public bool Take( PlayerController player )
	{
		if ( !player.IsValid() || player.GetComponentInParent<BaseChair>() is not null || Seats.FirstOrDefault( x => !x.IsOccupied ) is not { } seat )
			return false;
		seat.Take( player );
		return true;
	}

	[Rpc.Host]
	internal void AskForDoor()
	{
		Open = !Open;
	}

	/// <summary>How far in and how high the floor behind the door is, and how long somebody takes to get up there, in seconds.</summary>
	const float In = 2.75f, Sill = 1.34f, Climbs = 0.45f;

	Vector3 climbsFrom;
	float climbed = -1;

	/// <summary>
	/// The floor in there is too high up to step onto. Whoever walks up to the open door from outside climbs in. Every machine does it for
	/// its own player.
	/// </summary>
	bool ClimbIn()
	{
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !Ready || !player.IsValid() || !player.Body.IsValid() || player.Tags.Has( "noclip" ) || player.GetComponentInParent<BaseChair>() is not null || !Open || Speed > 3 )
		{
			climbed = -1;
			return false;
		}
		var to = ShuttleSource.At( In, ShuttleSource.DoorAt.Position.x / Space.Metre, Sill ).Position;
		if ( climbed < 0 )
		{
			// In metres: how far out from the door they are, how far aside, and how far below the floor
			var off = (WorldTransform.PointToLocal( player.WorldPosition ) - to) / Space.Metre;
			float below = -off.z, outward = -off.y;
			var wish = WorldRotation.Inverse * player.WishVelocity;
			if ( MathF.Abs( off.x ) > 0.6f || outward is < 0.6f or > 2f || below is < 0.25f or > 2.2f || wish.y < 40 || wish.y < MathF.Abs( wish.x ) )
				return false;
			(climbsFrom, climbed) = (WorldTransform.PointToLocal( player.WorldPosition ), 0);
		}
		climbed = MathF.Min( climbed + Time.Delta / Climbs, 1 );
		// Up along the side first, and then over the sill
		float up = MathF.Sin( Math.Clamp( climbed / 0.7f, 0, 1 ) * MathF.PI / 2 ), over = Math.Clamp( (climbed - 0.35f) / 0.65f, 0, 1 );
		over = over * over * (3 - 2 * over);
		var at = new Vector3( MathX.Lerp( climbsFrom.x, to.x, over ), MathX.Lerp( climbsFrom.y, to.y, over ), MathX.Lerp( climbsFrom.z, to.z, up ) );
		player.WorldPosition = WorldTransform.PointToWorld( at );
		player.Body.Velocity = body.IsValid() ? body.Velocity : Vector3.Zero;
		if ( climbed >= 1 )
			climbed = -1;
		return true;
	}

	/// <summary>Somewhere to stand beside it, by its door if there's room, or null when it's too high up for that.</summary>
	internal Vector3? Beside()
	{
		if ( Weightless || Speed > 2 || Height > 2.2f )
			return null;
		foreach ( var (x, y) in new[] { (5.2f, 1.5f), (6.4f, 1.5f), (5.6f, 4f), (5.6f, -1.5f), (-5.4f, 1.5f), (-5.8f, 4f), (0f, 20f), (0f, -23f) } )
		{
			var at = WorldTransform.PointToWorld( ShuttleSource.At( x, y, 1.2f ).Position );
			var fits = Scene.Trace.Box( new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) ), at + Vector3.Up * 20, at + Vector3.Down * 220 ).WithoutTags( "trigger", "player" ).Run();
			if ( fits.Hit && !fits.StartedSolid )
				return fits.EndPosition + Vector3.Up;
		}
		return null;
	}

	// ---- Flying

	/// <summary>What the pilot wants, from their own machine.</summary>
	/// <param name="wanted">Ahead, to the left and up, each from -1 to 1.</param>
	/// <param name="to">Which way its nose is to go.</param>
	[Rpc.Host( NetFlags.Unreliable )]
	internal void Steer( Vector3 wanted, bool fast, Rotation to )
	{
		if ( Pilot is not { } pilot || (pilot.Network.Owner ?? Connection.Host) != Rpc.Caller || !byItself || !wanted.IsFinite )
			return;
		Set( wanted, fast, to );
	}

	void Set( Vector3 wanted, bool fast, Rotation to )
	{
		(move, boost, asked) = (new Vector3( Math.Clamp( wanted.x, -1, 1 ), Math.Clamp( wanted.y, -1, 1 ), Math.Clamp( wanted.z, -1, 1 ) ), fast, 0);
		if ( to.Forward.IsFinite && to.Forward.Length > 0.5f )
			aim = to.Normal;
	}

	/// <summary>Has it fly like that for a while, whoever is in it. For whatever else would like to steer it. Host only.</summary>
	public void Fly( Vector3 wanted, bool fast, Rotation to, float seconds )
	{
		Set( wanted, fast, to );
		byItself = seconds;
	}

	// Whoever stands in it on this machine: where it was a moment ago, how fast the spot under them went, and where in it they are
	Transform before;
	Vector3 carried, place;
	bool within;

	/// <summary>
	/// Keeps whoever stands or walks in it where they are in it, whichever way it goes. By themselves they'd slide off through the wall in
	/// the first quick turn, or lean on it and hold it back. Every machine does it for its own player.
	/// </summary>
	void Carry()
	{
		var (was, now) = (before, WorldTransform);
		before = now;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !Ready || Landed || !player.IsValid() || !player.Body.IsValid() || player.Tags.Has( "noclip" ) || player.GetComponentInParent<BaseChair>() is not null )
		{
			within = false;
			return;
		}
		float delta = MathF.Max( Time.Delta, 0.001f );
		var at = now.PointToLocal( player.WorldPosition );
		if ( !within || at.Distance( place ) > 3 * Space.Metre )
		{
			// They've only just got up, or something else has put them somewhere
			within = Inside( now, player.WorldPosition + Vector3.Up * 20 );
			(place, carried) = (at, (now.PointToWorld( at ) - was.PointToWorld( at )) / delta);
			return;
		}
		// Of the way that they went in it, what's left is what they walked themselves. Up and down there are its steps
		var wish = now.Rotation.Inverse * player.WishVelocity;
		var gone = Walked( at - place, wish * delta );
		if ( !Open || Inside( now, now.PointToWorld( place + gone ) + Vector3.Up * 20 ) )
			place += gone;
		else
		{
			// Out through the door
			within = false;
			return;
		}
		var way = (now.PointToWorld( place ) - was.PointToWorld( place )) / delta;
		player.WorldPosition = now.PointToWorld( place );
		player.Body.Velocity = way + now.Rotation * Walked( now.Rotation.Inverse * (player.Body.Velocity - carried), wish );
		carried = way;
	}

	/// <summary>What of a movement is no more than somebody wants, who may also be sliding along a wall. How far it goes up or down is left alone.</summary>
	static Vector3 Walked( Vector3 went, Vector3 wish )
	{
		wish = wish.WithZ( 0 );
		float most = wish.Length;
		if ( most < 0.01f )
			return new Vector3( 0, 0, went.z );
		var ahead = wish / most;
		var side = new Vector3( -ahead.y, ahead.x, 0 );
		return (ahead * Math.Clamp( went.Dot( ahead ), 0, most ) + side * Math.Clamp( went.Dot( side ), -most * 0.5f, most * 0.5f )).WithZ( went.z );
	}

	protected override void OnFixedUpdate()
	{
		if ( !ClimbIn() )
			Carry();
		if ( IsProxy || !Networking.IsHost || !Ready || !body.IsValid() )
			return;
		float delta = Time.Delta, metre = Space.Metre;
		if ( delta <= 0 )
			return;
		var gravity = Scene.PhysicsWorld.Gravity;
		if ( looked > 0.3f )
		{
			looked = 0;
			var middle = WorldTransform.PointToWorld( ShuttleSource.At( 0, 0, 3 ).Position );
			floats = Maps.StationWorld.InSpace( Scene, middle ) || Maps.StationWorld.Floats( Scene, middle, out _, out _ );
		}
		Weightless = gravity.Length < 1 || floats;
		Speed = body.Velocity.Length / metre;
		Height = Below();

		bool scripted = !byItself, led = scripted || Pilot.IsValid();
		if ( !led || !scripted && asked > 0.6f )
			(move, boost) = (default, false);
		if ( !led && !returning )
		{
			// It's a thing like any other then, for the physics gun and whatever pushes it
			Rest( 0 );
			return;
		}
		if ( led )
			returning = !Landed;

		// Somebody has frozen it
		if ( !body.MotionEnabled )
		{
			Engines = led ? 0.12f : 0;
			(returning, given) = (false, default);
			return;
		}

		bool wantsOff = move.z > 0.1f || MathF.Abs( move.x ) > 0.1f;
		if ( Landed )
		{
			if ( !wantsOff && Height < 0.7f && !Weightless )
			{
				Rest( led ? 0.12f : 0 );
				return;
			}
			Landed = false;
			aim = Weightless ? aim : WorldRotation;
		}
		else if ( !wantsOff && !Weightless && Height < 0.22f && Speed < 1.2f )
		{
			Landed = true;
			returning = false;
			Rest( led ? 0.12f : 0 );
			return;
		}

		// Nobody steers it, and yet it goes somewhere else than it's told: somebody has hold of it
		if ( !led )
		{
			against = (body.Velocity - given).Length > 90 && given != default ? against + delta : 0;
			if ( against > 0.25f )
			{
				(returning, against, given) = (false, 0, default);
				return;
			}
		}

		body.Gravity = false;
		Turn( led, delta );
		Move( led, delta );
		given = body.Velocity;

		float works = MathF.Abs( move.x ) * (boost && move.x > 0 ? 2 : 1);
		Engines = MathX.Lerp( Engines, MathF.Max( 0.3f + MathF.Abs( move.z ) * 0.25f, works ), 1 - MathF.Exp( -delta * 3 ) );
	}

	/// <summary>It lies there, or floats by, and does nothing of its own.</summary>
	void Rest( float engines )
	{
		body.Gravity = !Weightless;
		Engines = engines;
		given = default;
		if ( Height < 0.7f || Weightless )
			Landed = !Weightless;
	}

	/// <summary>How much room there is under it.</summary>
	float Below()
	{
		float least = Far;
		foreach ( var foot in Feet )
		{
			var from = WorldTransform.PointToWorld( foot );
			// From a little further up, as it may have sunk into something soft
			var hit = Scene.Trace.Ray( from + Vector3.Up * 20, from + Vector3.Down * Far * Space.Metre ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
			if ( hit.Hit )
				least = MathF.Min( least, MathF.Max( hit.Distance - 20, 0 ) / Space.Metre );
		}
		return least;
	}

	void Turn( bool led, float delta )
	{
		var its = WorldRotation;
		var to = aim;
		if ( !Weightless )
		{
			// It stays the right way up, leans into its turns, and keeps its nose and wings off of the ground
			var ahead = led ? aim.Angles() : its.Angles();
			float tips = Tips( 21 ), leans = Tips( 13 );
			float way = MathX.DeltaDegrees( its.Angles().yaw, ahead.yaw );
			float quick = 0.35f + 0.65f * Math.Clamp( Speed / Cruise, 0, 1 );
			to = Rotation.From( led ? Math.Clamp( ahead.pitch, -MathF.Min( 40, tips ), MathF.Min( 40, tips ) ) : 0, ahead.yaw, led ? Math.Clamp( -(way * 0.7f + move.y * 26) * quick, -MathF.Min( 38, leans ), MathF.Min( 38, leans ) ) : 0 );
		}
		else if ( !led )
			to = its;

		var off = to * its.Inverse;
		if ( off.w < 0 )
			off = new Rotation( -off.x, -off.y, -off.z, -off.w );
		var axis = new Vector3( off.x, off.y, off.z );
		float part = axis.Length;
		var wanted = part < 1e-5f ? Vector3.Zero : axis / part * MathF.Min( 2 * MathF.Atan2( part, off.w ) * 1.6f, Turns );
		body.AngularVelocity += (wanted - body.AngularVelocity).ClampLength( TurnsBy * delta );
	}

	/// <summary>How far it may be tipped where it is, for something that reaches that many metres from its middle.</summary>
	float Tips( float reach ) => MathF.Asin( Math.Clamp( (Height - 0.3f) / reach, 0, 1 ) ).RadianToDegree();

	void Move( bool led, float delta )
	{
		var its = WorldRotation;
		var up = Weightless ? its.Up : Vector3.Up;
		var wanted = its.Forward * (move.x > 0 ? move.x * (boost ? Fast : Cruise) : move.x * Astern) + up * move.z * Rise;
		if ( !Weightless )
		{
			// Along the ground until there's room to tip it
			if ( Height < 2 && move.x != 0 && move.z >= 0 )
				wanted += up * 3;
			if ( !led && Speed < 8 && Height < Far )
				wanted -= up * 5;
			// It's set down gently, from however high
			wanted = wanted.WithZ( MathF.Max( wanted.z, -(0.45f + Height * 0.7f) ) );
		}
		wanted *= Space.Metre;
		var now = body.Velocity;
		bool gains = wanted.Length > now.Length;
		body.Velocity = now + (wanted - now).ClampLength( (gains ? boost ? GainsFast : Gains : Brakes) * Space.Metre * delta );
		// Its door doesn't stay open at any speed
		if ( Open && Speed > 6 )
			Open = false;
	}

	// ---- What everybody has of it

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless )
			return;
		if ( Ready )
			(looks ??= new ShuttleLooks( this )).Update();
	}

	protected override void OnDisabled()
	{
		looks?.End();
		looks = null;
	}
}

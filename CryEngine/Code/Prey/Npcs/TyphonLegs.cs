using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// A Mimic's four legs, which go where there's something to stand on. While it gets about, each foot is put down somewhere and
/// stays there until the leg has to move on, two at a time, so it always stands on the other two. While it does something else, its
/// legs do what the animation has them do, over the ground as it is there. Every machine works that out for itself.
/// </summary>
[Hide]
public sealed class TyphonLegs : Component
{
	const float M = Space.Metre;

	/// <summary>Further away than this nobody sees where the feet are.</summary>
	const float Seen = 55 * M;

	/// <summary>Joints of a leg, how much of a stride a foot stays down, and how far it gets from the hip at most.</summary>
	const int Joints = 13;
	const float Down = 0.56f, Reach = 1.7f * M;

	/// <summary>How far above and below a foothold may be, from where the Mimic is.</summary>
	const float Above = 0.6f * M, Below = 0.75f * M;

	static readonly string[] Trunk = { "cog_jnt", "neck_jnt", "limbIKLimit_jnt", "head_jnt", "tentacle01ABody_jnt", "tentacle01BBody_jnt", "tentacle01CBody_jnt", "tentacle01DBody_jnt" };

	sealed class Leg
	{
		public int[] Bones;

		/// <summary>Which way each joint is turned when its leg goes straight ahead, from how the skeleton rests.</summary>
		public Rotation[] Turns;
		public float Length;

		/// <summary>Where the foot is while it stands, seen from the middle, and which two go together.</summary>
		public Vector3 Home;
		public int Pair;
		public float Behind;

		// How the animation has it, and how it comes to be
		public readonly Transform[] Posed = new Transform[Joints];
		public readonly Vector3[] Bent = new Vector3[Joints];
		public readonly Rotation[] Turned = new Rotation[Joints];

		public bool Stands, Lost;
		public Vector3 Foot, From, To, Slack, Stray;
		public GameObject On;
		public Vector3 OnAt;
		public float Along, Lasts, Lift;

		/// <summary>How much it's held to the ground while an animation moves it.</summary>
		public float Firm;
		public int Stride;
		public TimeSince SinceDown;
		public TimeUntil Shuffles;
	}

	enum Way { Free, Shows, Goes, Clings }

	Typhon npc;
	SkinnedModelRenderer body;
	IDisposable hook;
	Leg[] legs;
	int[] trunk;
	bool begun;
	Way way;
	Vector3 before, velocity;
	float yawBefore, turning, clock, shape, settle, hugs;
	Rotation lean = Rotation.Identity;

	/// <summary>How many feet have come down, for whoever makes the sound of that.</summary>
	internal int Steps { get; private set; }

	/// <summary>It walks by itself, and not as an animation has it.</summary>
	internal bool Going => begun && way == Way.Goes;

	internal static void Add( Typhon npc )
	{
		if ( !Application.IsDedicatedServer && npc.Kind.Rig == Rig.Mimic && npc.GetComponent<TyphonLegs>( true ) is null )
			OwnPart.AddTo<TyphonLegs>( npc.GameObject );
	}

	protected override void OnEnabled() => hook = Scene.AddHook( GameObjectSystem.Stage.UpdateBones, 10, Pose, nameof( TyphonLegs ), "Puts a Mimic's feet on the ground" );

	protected override void OnDisabled()
	{
		hook?.Dispose();
		hook = null;
	}

	/// <summary>Finds out which bones there are, and how they rest.</summary>
	bool Prepare()
	{
		npc = GetComponent<Typhon>();
		if ( !npc.IsValid() || !npc.Ready || !npc.Renderer.IsValid() || npc.Renderer.Model is not { } model || PreyGameMount.Current is not { } host )
			return false;
		body = npc.Renderer;
		var rests = host.GetSource( npc.Kind.Rig );
		int Bone( string name ) => model.Bones.GetBone( name )?.Index ?? -1;
		trunk = Trunk.Select( Bone ).Where( x => x >= 0 ).ToArray();
		var made = new List<Leg>();
		foreach ( var (which, home, pair, behind) in new[] { ("D", new Vector3( 1, 1, 0 ), 0, 0f), ("A", new Vector3( -1, -1, 0 ), 0, 0.05f), ("C", new Vector3( 1, -1, 0 ), 1, 0f), ("B", new Vector3( -1, 1, 0 ), 1, 0.05f) } )
		{
			var names = Enumerable.Range( 1, Joints ).Select( x => $"tentacle{x:00}{which}_jnt" ).ToArray();
			var bones = names.Select( Bone ).ToArray();
			var own = names.Select( rests.IndexOf ).ToArray();
			if ( bones.Contains( -1 ) || own.Contains( -1 ) )
				return false;
			var leg = new Leg { Bones = bones, Home = home * 0.32f * M, Pair = pair, Behind = behind, Turns = new Rotation[Joints] };
			for ( int i = 0; i < Joints; i++ )
			{
				int from = Math.Min( i, Joints - 2 );
				var along = rests.Bind[own[from + 1]].Position - rests.Bind[own[from]].Position;
				if ( i == from )
					leg.Length += along.Length;
				leg.Turns[i] = Rotation.LookAt( along, Vector3.Up ).Inverse * rests.Bind[own[i]].Rotation;
			}
			made.Add( leg );
		}
		legs = made.ToArray();
		return true;
	}

	/// <summary>Right after the animation has had its say, and before anything asks where the bones are.</summary>
	void Pose()
	{
		if ( legs is null && !Prepare() )
			return;
		if ( !npc.IsValid() || !npc.Ready || npc.Dying || !body.IsValid() || !body.Enabled || !body.Active || body.SceneModel is not { } shown || !shown.IsValid()
			|| npc.Disguise is not null || npc.Limp || Scene.Camera is not { } camera || !camera.IsValid() || camera.WorldPosition.Distance( npc.WorldPosition ) > Seen )
		{
			begun = false;
			return;
		}

		float delta = MathF.Min( Time.Delta, 0.1f );
		// Where its body belongs. When it comes apart that's somewhere else for a moment, and its legs are too
		var settled = npc.GetComponent<TyphonGlitch>()?.Settled ?? body.LocalTransform;
		var at = npc.WorldTransform.WithScale( 1 ).ToWorld( settled );
		var drawn = body.WorldTransform;

		foreach ( var leg in legs )
		{
			for ( int i = 0; i < Joints; i++ )
				leg.Posed[i] = at.ToWorld( drawn.ToLocal( shown.GetBoneWorldTransform( leg.Bones[i] ) ) );
		}

		if ( !begun || at.Position.Distance( before ) > 4 * M )
			Begin( at );
		Follow( at, delta );

		var now = WayNow();
		if ( now != way )
			Change( now, at );
		switch ( way )
		{
			case Way.Goes:
				Go( at, delta );
				break;
			case Way.Shows:
				Show( at, delta );
				break;
			case Way.Clings:
				Cling( delta );
				break;
			default:
				foreach ( var leg in legs )
					leg.Foot = leg.Posed[^1].Position;
				Settle( 0, Rotation.Identity, delta );
				break;
		}
		shape = Toward( shape, way == Way.Goes ? 1 : 0, delta * 9 );
		foreach ( var leg in legs )
			leg.Slack *= MathF.Exp( -delta * 13 );
		if ( way == Way.Free && shape <= 0 && MathF.Abs( settle ) < 0.1f && legs.All( x => x.Slack.Length < 0.2f ) )
			return;

		// The body over its feet, and then the legs from there to them
		var cog = at.ToWorld( drawn.ToLocal( shown.GetBoneWorldTransform( trunk[0] ) ) );
		float bob = way == Way.Goes ? Bob( at.PointToLocal( cog.Position ).z ) : 0;
		hugs = MathX.Lerp( hugs, bob, 1 - MathF.Exp( -delta * 18 ) );
		var breath = way == Way.Clings ? -npc.WorldRotation.Forward * MathF.Sin( Time.Now * 3.1f ) * 0.02f * M + Vector3.Up * MathF.Sin( Time.Now * 2.3f ) * 0.015f * M : Vector3.Zero;
		var moved = Vector3.Up * (settle + hugs) + breath;
		Vector3 Moved( Vector3 point ) => at.Position + lean * (point - at.Position) + moved;
		Transform Drawn( Vector3 position, Rotation rotation, Vector3 scale )
		{
			var local = at.ToLocal( new Transform( position, rotation, scale ) );
			return drawn == at ? new Transform( position, rotation, scale ) : drawn.ToWorld( local );
		}

		foreach ( int bone in trunk )
		{
			var posed = at.ToWorld( drawn.ToLocal( shown.GetBoneWorldTransform( bone ) ) );
			shown.SetBoneWorldTransform( bone, Drawn( Moved( posed.Position ), lean * posed.Rotation, posed.Scale ) );
		}
		foreach ( var leg in legs )
		{
			Bend( leg, Moved( leg.Posed[0].Position ), leg.Foot + leg.Slack, at );
			for ( int i = 0; i < Joints; i++ )
				shown.SetBoneWorldTransform( leg.Bones[i], Drawn( leg.Bent[i], leg.Turned[i], leg.Posed[i].Scale ) );
		}
	}

	Way WayNow()
	{
		if ( npc.IsOnWall )
			return Way.Clings;
		if ( npc.Aloft || npc.Stuck )
			return Way.Free;
		if ( npc.Shown.Move is not { } move || npc.Shown.Lands )
			return Way.Goes;
		return move.Kind is MoveKind.Climb or MoveKind.Hold or MoveKind.Feed or MoveKind.Wall or MoveKind.Leap || TyphonDress.Splits( move ) ? Way.Free : Way.Shows;
	}

	void Begin( Transform at )
	{
		begun = true;
		way = Way.Free;
		(before, yawBefore) = (at.Position, at.Rotation.Yaw());
		velocity = Vector3.Zero;
		turning = settle = hugs = shape = 0;
		lean = Rotation.Identity;
		clock = Game.Random.Float();
		foreach ( var leg in legs )
			(leg.Foot, leg.Slack) = (leg.Posed[^1].Position, Vector3.Zero);
	}

	/// <summary>How it's going, however that comes about.</summary>
	void Follow( Transform at, float delta )
	{
		if ( delta <= 0 )
			return;
		velocity = Vector3.Lerp( velocity, (at.Position - before) / delta, 1 - MathF.Exp( -delta * 16 ) );
		float yaw = at.Rotation.Yaw();
		turning = MathX.Lerp( turning, Math.Clamp( Angles.NormalizeAngle( yaw - yawBefore ) / delta, -400, 400 ), 1 - MathF.Exp( -delta * 10 ) );
		(before, yawBefore) = (at.Position, yaw);
	}

	void Change( Way to, Transform at )
	{
		var was = way;
		way = to;
		foreach ( var leg in legs )
		{
			var shown = leg.Foot + leg.Slack;
			if ( to == Way.Goes )
			{
				// What's on the ground already stays there
				leg.Slack = Vector3.Zero;
				leg.Lost = false;
				(leg.Stray, leg.Shuffles) = (Vector3.Zero, Game.Random.Float( 0.2f, 2 ));
				if ( was != Way.Free && Find( at.Position, shown, out var spot, out var on ) && spot.Distance( shown ) < 0.09f * M )
					Stand( leg, spot, on, false );
				else
					Lift( leg, shown, 0.09f + 0.03f * leg.Pair, 0.05f * M );
				leg.Stride = Strides( leg );
			}
			else
			{
				(leg.Stands, leg.Firm) = (false, 1);
				var next = leg.Posed[^1].Position;
				leg.Foot = next;
				leg.Slack = shown - next;
			}
		}
	}

	// ---- Getting about

	int Strides( Leg leg ) => (int)MathF.Floor( clock + leg.Pair * 0.5f - leg.Behind + 4 );

	void Go( Transform at, float delta )
	{
		var flat = velocity.WithZ( 0 );
		float speed = flat.Length / M;
		bool going = speed > 0.45f;
		var ahead = going ? flat.Normal : Vector3.Zero;

		// The faster, the longer the strides, and the quicker as well
		float ground = Math.Clamp( 0.34f + 0.1f * speed, 0.38f, 1.3f ), cycle = going ? ground / (Down * speed) : 1;
		if ( going )
			clock = (clock + delta / cycle) % 1024;
		float spread = MathF.Max( ground / 2 - 0.14f, 0 ) * M;

		Vector3 Home( Leg leg, float later )
		{
			var home = Rotation.FromYaw( at.Rotation.Yaw() + turning * later ) * leg.Home;
			var place = at.Position + velocity.WithZ( 0 ) * later + home;
			return going ? place + ahead * (spread * Math.Clamp( home.Dot( ahead ) / (0.3f * M), -1, 1 ) + ground * M / 2) : place + leg.Stray;
		}

		Swap( at );
		foreach ( var leg in legs )
		{
			if ( leg.Stands )
			{
				Hold( leg, at );
				var others = legs.Where( x => x.Pair != leg.Pair );
				bool steady = others.All( x => x.Stands || x.Along > 0.85f );
				float far = leg.Foot.Distance( leg.Posed[0].Position );
				if ( far > Reach || leg.Lost )
				{
					Lift( leg, leg.Foot, 0.07f, 0.08f * M );
				}
				else if ( going )
				{
					float along = clock + leg.Pair * 0.5f - leg.Behind + 4;
					int stride = (int)MathF.Floor( along );
					along -= stride;
					if ( stride != leg.Stride && steady && along < 1 - Down )
					{
						leg.Stride = stride;
						Lift( leg, leg.Foot, MathF.Max( (1 - Down - along) * cycle, 0.05f ), Math.Clamp( 0.05f + 0.02f * speed, 0.06f, 0.24f ) * M );
					}
				}
				else
				{
					// It can't keep still for long
					if ( leg.Shuffles )
					{
						leg.Shuffles = Game.Random.Float( 0.7f, 3.5f );
						leg.Stray = new Vector3( Game.Random.Float( -0.12f, 0.12f ), Game.Random.Float( -0.12f, 0.12f ), 0 ) * M;
					}
					float off = (leg.Foot - Home( leg, 0 )).WithZ( 0 ).Length / M;
					if ( steady && (off > 0.2f || off > 0.07f && leg.SinceDown > 0.35f) )
						Lift( leg, leg.Foot, 0.12f, 0.07f * M );
				}
				if ( leg.Stands )
					continue;
			}

			// On its way to the next foothold, which is wherever that turns out to be by then
			leg.Along += delta / leg.Lasts;
			float left = MathF.Max( 1 - leg.Along, 0 ) * leg.Lasts;
			if ( leg.Along < 0.8f || leg.On is null )
			{
				leg.Lost = !Find( at.Position, Home( leg, left ), out leg.To, out leg.On );
				if ( leg.Lost )
					leg.To = Home( leg, left ).WithZ( at.Position.z ) - Vector3.Up * 0.1f * M;
			}
			if ( leg.Along >= 1 )
			{
				Stand( leg, leg.To, leg.On, true );
				continue;
			}
			float eased = leg.Along * leg.Along * (3 - 2 * leg.Along);
			leg.Foot = Vector3.Lerp( leg.From, leg.To, eased ) + Vector3.Up * leg.Lift * 4 * leg.Along * (1 - leg.Along);
		}

		Stoop( at, legs.Select( x => x.Stands ? x.Foot : x.To ), speed, delta );
	}

	void Lift( Leg leg, Vector3 from, float lasts, float high )
	{
		(leg.Stands, leg.From, leg.Foot, leg.Along, leg.Lasts, leg.Lift, leg.On) = (false, from, from, 0, lasts, high, null);
	}

	void Stand( Leg leg, Vector3 at, GameObject on, bool heard )
	{
		(leg.Stands, leg.Foot, leg.On, leg.SinceDown) = (true, at, on, 0);
		leg.OnAt = on.IsValid() ? on.WorldTransform.PointToLocal( at ) : at;
		if ( heard && !leg.Lost )
			Steps++;
	}

	/// <summary>A foot stays where it was put, also on what moves, until there's nothing there any more.</summary>
	void Hold( Leg leg, Transform at )
	{
		if ( leg.Lost )
			return;
		if ( leg.On is not null && !leg.On.IsValid() )
			leg.Lost = true;
		else if ( leg.On is not null )
			leg.Foot = leg.On.WorldTransform.PointToWorld( leg.OnAt );
	}

	/// <summary>
	/// Its body is the same from four sides, and when it turns sharply it's suddenly the other way around. Then it's another leg
	/// that stands where one stood.
	/// </summary>
	void Swap( Transform at )
	{
		if ( MathF.Abs( turning ) < 60 )
			return;
		// In the order that they go around it
		var around = new[] { legs[0], legs[3], legs[1], legs[2] };
		var feet = around.Select( x => (x.Foot - at.Position).WithZ( 0 ) ).ToArray();
		float Off( int by ) => Enumerable.Range( 0, 4 ).Sum( i => feet[(i + by) % 4].Normal.Dot( (at.Rotation * around[i].Home).Normal ) );
		int best = Enumerable.Range( 0, 4 ).MaxBy( Off );
		if ( best == 0 || Off( best ) < Off( 0 ) + 1.2f )
			return;
		var were = around.Select( x => (x.Stands, x.Lost, x.Foot, x.From, x.To, x.On, x.OnAt, x.Along, x.Lasts, x.Lift, x.SinceDown) ).ToArray();
		for ( int i = 0; i < 4; i++ )
		{
			var leg = around[i];
			(leg.Stands, leg.Lost, leg.Foot, leg.From, leg.To, leg.On, leg.OnAt, leg.Along, leg.Lasts, leg.Lift, leg.SinceDown) = were[(i + best) % 4];
			leg.Stride = Strides( leg );
		}
	}

	// ---- The ground

	/// <summary>
	/// What's to stand on closest to some place that its body can get a leg to: the floor there or a step, a wall that's in between,
	/// or the edge where the floor ends.
	/// </summary>
	bool Find( Vector3 from, Vector3 want, out Vector3 spot, out GameObject on )
	{
		(spot, on) = (want, null);
		var waist = from + Vector3.Up * 0.34f * M;
		var over = want.WithZ( waist.z );
		var wall = Trace( waist, over ).Run();
		if ( wall.Hit && !wall.StartedSolid )
		{
			// On the wall itself, a little lower than where the leg comes from
			if ( MathF.Abs( wall.Normal.z ) < 0.6f && Trace( wall.HitPosition + wall.Normal * 4 + Vector3.Down * 0.2f * M, wall.HitPosition - wall.Normal * 6 + Vector3.Down * 0.2f * M ).Run() is { Hit: true, StartedSolid: false } lower )
			{
				(spot, on) = (lower.HitPosition, lower.GameObject);
				return true;
			}
			over = wall.HitPosition + wall.Normal * 3;
		}

		for ( int i = 0; i < 4; i++ )
		{
			var top = Vector3.Lerp( over, waist, i * 0.3f );
			var down = Trace( top + Vector3.Up * (Above - 0.34f * M), top.WithZ( from.z - Below ) ).Run();
			// It may be under something
			if ( down.StartedSolid )
				down = Trace( top, top.WithZ( from.z - Below ) ).Run();
			if ( !down.Hit || down.StartedSolid )
				continue;
			(spot, on) = (down.HitPosition, down.GameObject);
			return true;
		}
		return false;
	}

	SceneTrace Trace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player", "ragdoll", "debris" );

	/// <summary>Its body goes up and down with its feet, and leans as they do.</summary>
	void Stoop( Transform at, IEnumerable<Vector3> feet, float speed, float delta )
	{
		var all = feet.Select( x => at.PointToLocal( x ) ).ToArray();
		float middle = all.Average( x => x.z );
		float Rise( Func<Vector3, float> side )
		{
			float apart = all.Sum( x => side( x ) * side( x ) );
			return apart < 1 ? 0 : all.Sum( x => side( x ) * (x.z - middle) ) / apart;
		}
		float pitch = Math.Clamp( MathF.Atan( Rise( x => x.x ) ).RadianToDegree(), -32, 32 ), roll = Math.Clamp( MathF.Atan( Rise( x => x.y ) ).RadianToDegree(), -32, 32 );
		// Into where it's going, too
		var pushed = at.Rotation.Inverse * velocity.WithZ( 0 ) / M;
		var over = Rotation.FromAxis( Vector3.Left, -pitch * 0.85f + Math.Clamp( pushed.x, -12, 12 ) * 0.7f ) * Rotation.FromAxis( Vector3.Forward, roll * 0.85f - Math.Clamp( pushed.y, -12, 12 ) * 0.7f );
		// Not into what's right under it, when it's the only thing there
		if ( Trace( at.Position + Vector3.Up * 0.4f * M, at.Position - Vector3.Up * 0.4f * M ).Run() is { Hit: true, StartedSolid: false } under )
			middle = MathF.Max( middle, under.HitPosition.z - at.Position.z - (way == Way.Goes ? 0.1f : 0.02f) * M );
		Settle( Math.Clamp( middle, -0.34f * M, 0.34f * M ), at.Rotation * over * at.Rotation.Inverse, delta );
	}

	void Settle( float high, Rotation over, float delta )
	{
		settle = MathX.Lerp( settle, high, 1 - MathF.Exp( -delta * 14 ) );
		lean = Rotation.Slerp( lean, over, 1 - MathF.Exp( -delta * 9 ) );
	}

	/// <summary>How much lower its body is than the animation has it: that jumps along, and this keeps to the ground.</summary>
	float Bob( float high )
	{
		float speed = velocity.WithZ( 0 ).Length / M;
		float stays = Math.Clamp( (speed - 1) / 5, 0, 1 );
		float wants = (0.32f - 0.05f * stays) * M + (high - 0.32f * M) * MathX.Lerp( 0.9f, 0.25f, stays );
		return wants + (speed > 0.45f ? MathF.Sin( clock * MathF.Tau * 2 ) * 0.018f * M : 0) - high;
	}

	// ---- What an animation has them do

	/// <summary>The feet go where the animation has them, as far above the ground there as they are above the floor in it.</summary>
	void Show( Transform at, float delta )
	{
		var under = new List<Vector3>();
		// It never lets go of the ground altogether: the two lowest stay on it, unless they're far up
		float High( Leg leg ) => leg.Posed[^1].Position.z - at.Position.z;
		var low = legs.OrderBy( x => High( x ) - x.Firm * 0.06f * M ).Take( 2 ).ToArray();
		foreach ( var leg in legs )
		{
			bool firm = High( leg ) < 0.05f * M || low.Contains( leg ) && High( leg ) < 0.7f * M;
			leg.Firm = Toward( leg.Firm, firm ? 1 : 0, delta * 9 );
			var foot = leg.Posed[^1].Position;
			float high = foot.z - at.Position.z;
			var top = foot.WithZ( at.Position.z + Above );
			var down = Trace( top, foot.WithZ( at.Position.z - Below ) ).Run();
			if ( down.StartedSolid )
				down = Trace( foot.WithZ( at.Position.z + 0.3f * M ), foot.WithZ( at.Position.z - Below ) ).Run();
			if ( !down.Hit || down.StartedSolid )
			{
				leg.Foot = foot;
				continue;
			}
			// What it swings at someone goes where it swings
			float near = 1 - Math.Clamp( (high / M - 0.35f) / 0.4f, 0, 1 );
			float over = foot.z + (down.HitPosition.z - at.Position.z) * near;
			leg.Foot = foot.WithZ( MathF.Max( MathX.Lerp( over, down.HitPosition.z, leg.Firm ), down.HitPosition.z ) );
			if ( near > 0.5f )
				under.Add( down.HitPosition );
		}
		if ( under.Count > 2 )
			Stoop( at, under, 0, delta );
	}

	/// <summary>Its feet are on the wall, wherever that is behind them.</summary>
	void Cling( float delta )
	{
		var into = npc.WorldRotation.Forward;
		foreach ( var leg in legs )
		{
			var foot = leg.Posed[^1].Position;
			var wall = Trace( foot - into * 0.45f * M, foot + into * 0.45f * M ).Run();
			leg.Foot = wall.Hit && !wall.StartedSolid ? wall.HitPosition : foot;
		}
		Settle( 0, Rotation.Identity, delta );
	}

	// ---- The shape of a leg

	/// <summary>
	/// Bends a leg from the hip to the foot: as the animation has it, stretched to where those are, or up and over in an arch, or
	/// anything in between.
	/// </summary>
	void Bend( Leg leg, Vector3 hip, Vector3 foot, Transform at )
	{
		Vector3 atHip = hip - leg.Posed[0].Position, atFoot = foot - leg.Posed[^1].Position;
		for ( int i = 0; i < Joints; i++ )
			leg.Bent[i] = leg.Posed[i].Position + Vector3.Lerp( atHip, atFoot, i / (Joints - 1f) );
		for ( int i = 0; i < Joints; i++ )
		{
			int from = Math.Min( i, Joints - 2 );
			Vector3 was = leg.Posed[from + 1].Position - leg.Posed[from].Position, now = leg.Bent[from + 1] - leg.Bent[from];
			leg.Turned[i] = Rotation.FromToRotation( was.Normal, now.Normal ) * leg.Posed[i].Rotation;
		}
		if ( shape <= 0 )
			return;

		var span = foot - hip;
		float wide = MathF.Max( span.Length, 2 );
		span = span.Length < 0.5f ? Vector3.Down : span / span.Length;
		var outward = (hip - at.Position).WithZ( 0 ).Normal;
		var up = (Vector3.Up + outward * 0.45f).SubtractDirection( span );
		up = up.Length < 0.05f ? outward : up.Normal;
		var aside = span.Cross( up );

		// It gives when that isn't long enough
		float half = Half( wide / MathF.Max( leg.Length, wide * 1.07f ) ), radius = wide / (2 * MathF.Sin( half ));
		var middle = hip + span * (wide / 2) - up * radius * MathF.Cos( half );
		float whole = MathF.Min( shape, 1 );
		whole = whole * whole * (3 - 2 * whole);
		float wriggles = Time.Now * 5 + leg.Home.x + leg.Home.y * 2;
		for ( int i = 0; i < Joints; i++ )
		{
			float along = i / (Joints - 1f), angle = -half + 2 * half * along;
			var outside = span * MathF.Sin( angle ) + up * MathF.Cos( angle );
			float loose = MathF.Sin( along * MathF.PI );
			var point = middle + outside * radius + (aside * MathF.Sin( wriggles - along * 7 ) + outside * MathF.Sin( wriggles * 0.7f - along * 9 ) * 0.6f) * loose * 0.014f * M;
			leg.Bent[i] = Vector3.Lerp( leg.Bent[i], point, whole );
		}
		for ( int i = 0; i < Joints; i++ )
		{
			int from = Math.Min( i, Joints - 2 );
			var goes = leg.Bent[from + 1] - leg.Bent[from];
			float angle = -half + 2 * half * (i / (Joints - 1f));
			var turned = Rotation.LookAt( goes.Normal, span * MathF.Sin( angle ) + up * MathF.Cos( angle ) ) * leg.Turns[i];
			leg.Turned[i] = whole >= 1 ? turned : Rotation.Slerp( leg.Turned[i], turned, whole );
		}
	}

	/// <summary>Half the angle of an arc whose ends are this far apart, as a part of how long it is.</summary>
	static float Half( float part )
	{
		float least = 0.05f, most = 2.7f;
		for ( int i = 0; i < 14; i++ )
		{
			float half = (least + most) / 2;
			if ( MathF.Sin( half ) / half > part )
				least = half;
			else
				most = half;
		}
		return (least + most) / 2;
	}

	static float Toward( float from, float to, float step ) => from < to ? MathF.Min( from + step, to ) : MathF.Max( from - step, to );
}

using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// A dead body falling. The game's death clips stop in mid-air poses, with the limbs still up, because physics finishes
/// them; this is that part. A humanoid becomes fifteen linked bodies, anything else one, and the gun drops by itself.
/// Every machine lets its own copy fall: nothing depends on where a corpse lies.
/// </summary>
internal sealed class EnemyFall
{
	const float Metre = 39.37f, Fastest = 900;

	enum Link { None, Swing, Bend }

	/// <param name="Bone">The bone it moves.</param>
	/// <param name="Parent">The part it hangs on.</param>
	/// <param name="End">The bone it reaches to; its own, for a shape that stands on it.</param>
	/// <param name="Radius">In metres, on a body with its hips one metre up.</param>
	/// <param name="Limit">How far it swings from the middle of its reach, or bends from straight, in degrees.</param>
	/// <param name="Twist">How far it turns about its own length.</param>
	/// <param name="Lean">Where the middle of its reach is, turned forward from how it hangs at rest.</param>
	readonly record struct Part( uint Bone, int Parent, uint End, float Radius, float Mass, Link Link = Link.None, float Limit = 0, float Twist = 0, float Lean = 0 );

	static readonly Part[] Human =
	[
		new( HumanBones.Pelvis, -1, 0, 0.12f, 14 ),
		new( HumanBones.Chest, 0, HumanBones.Neck, 0.14f, 22, Link.Swing, 45, 30 ),
		new( HumanBones.Head, 1, HumanBones.Head, 0.09f, 5, Link.Swing, 45, 45 ),
		new( HumanBones.LeftThigh, 0, HumanBones.LeftCalf, 0.075f, 9, Link.Swing, 80, 35, 40 ),
		new( HumanBones.LeftCalf, 3, HumanBones.LeftFoot, 0.055f, 5, Link.Bend, 145 ),
		new( HumanBones.LeftFoot, 4, HumanBones.LeftToe, 0.045f, 1.5f, Link.Swing, 40, 15 ),
		new( HumanBones.RightThigh, 0, HumanBones.RightCalf, 0.075f, 9, Link.Swing, 80, 35, 40 ),
		new( HumanBones.RightCalf, 6, HumanBones.RightFoot, 0.055f, 5, Link.Bend, 145 ),
		new( HumanBones.RightFoot, 7, HumanBones.RightToe, 0.045f, 1.5f, Link.Swing, 40, 15 ),
		new( HumanBones.LeftUpperArm, 1, HumanBones.LeftForearm, 0.05f, 3, Link.Swing, 100, 90, 25 ),
		new( HumanBones.LeftForearm, 9, HumanBones.LeftHand, 0.042f, 2, Link.Bend, 145 ),
		new( HumanBones.LeftHand, 10, HumanBones.LeftGrip, 0.035f, 0.8f, Link.Swing, 60, 60 ),
		new( HumanBones.RightUpperArm, 1, HumanBones.RightForearm, 0.05f, 3, Link.Swing, 100, 90, 25 ),
		new( HumanBones.RightForearm, 12, HumanBones.RightHand, 0.042f, 2, Link.Bend, 145 ),
		new( HumanBones.RightHand, 13, HumanBones.RightGrip, 0.035f, 0.8f, Link.Swing, 60, 60 ),
	];

	readonly TigerSkeleton skeleton;
	readonly Rigidbody[] bodies;
	readonly int[] partOf;
	readonly Rotation[] localRot;
	readonly Vector3[] localPos;
	readonly GameObject holder;
	readonly Rigidbody gun;
	readonly float lift;
	float age;

	/// <param name="under">What the pieces are kept under, so that they go when it does.</param>
	/// <param name="place">Where the body stands; the pose is in metres from there.</param>
	/// <param name="carried">What each bone carries, in its own space in inches.</param>
	/// <param name="speeds">How fast each bone was moving, in inches a second in the world.</param>
	public EnemyFall( GameObject under, Transform place, TigerSkeleton skeleton, Rotation[] rot, Vector3[] pos, Vector3[] speeds, GameObject weapon, int hand, BBox?[] carried )
	{
		this.skeleton = skeleton;
		int count = skeleton.Count;
		float size = place.Scale.x;
		localRot = new Rotation[count];
		localPos = new Vector3[count];
		partOf = new int[count];
		for ( int b = 0; b < count; b++ )
		{
			int p = skeleton.Parent[b];
			(localRot[b], localPos[b]) = p < 0 ? (rot[b], pos[b]) : (rot[p].Inverse * rot[b], rot[p].Inverse * (pos[b] - pos[p]));
			partOf[b] = -1;
		}

		int Bone( uint name ) => Array.IndexOf( skeleton.NameHash, name );
		bool human = IsHuman( skeleton );
		var parts = human ? Human : [new Part( skeleton.NameHash[0], -1, 0, 0, 60 )];
		var at = parts.Select( x => Bone( x.Bone ) ).ToArray();
		for ( int i = 0; i < parts.Length; i++ ) partOf[at[i]] = i;
		var restPos = skeleton.ModelPosition;
		var restRot = skeleton.ModelRotation;
		float build = human ? restPos[at[0]].z / 1.03f : 1;

		// A clip knows only flat ground: on a slope or a stair part of the body can be under it, and would fall for ever.
		var world = at.Select( b => place.ToWorld( new Transform( pos[b] * Metre, rot[b] ) ).WithScale( 1 ) ).ToArray();
		var scene = under.Scene;
		foreach ( var part in world )
		{
			var above = (world[0].Position + Vector3.Up * 24).WithX( part.Position.x ).WithY( part.Position.y );
			var tr = scene.Trace.Ray( above, above + Vector3.Down * 100 ).IgnoreGameObjectHierarchy( under ).WithTag( "solid" ).WithoutTags( "npc", "player", "ragdoll", "trigger" ).Run();
			if ( tr.Hit && !tr.StartedSolid ) lift = MathF.Max( lift, MathF.Min( tr.HitPosition.z + 1.5f - part.Position.z, 30 ) );
		}

		holder = new GameObject( under, true, "fallen" ) { NetworkMode = NetworkMode.Never };
		holder.Flags |= GameObjectFlags.NotSaved;
		holder.WorldTransform = Transform.Zero;

		bodies = new Rigidbody[parts.Length];
		for ( int i = 0; i < parts.Length; i++ )
		{
			var part = parts[i];
			int bone = at[i];
			var body = bodies[i] = Body( part.Mass, world[i].WithPosition( world[i].Position + Vector3.Up * lift ), speeds[bone] );
			Vector3 Rest( int other ) => restRot[bone].Inverse * (restPos[other] - restPos[bone]) * Metre * size;
			if ( !human )
			{
				var box = body.AddComponent<BoxCollider>();
				var around = BBox.FromPoints( Enumerable.Range( 0, count )
					.Where( b => skeleton.Parent[b] > 0 || skeleton.NameHash[b] == HumanBones.Pelvis )
					.Select( b => rot[bone].Inverse * (pos[b] - pos[bone]) * Metre * size ) );
				box.Center = around.Center;
				box.Scale = around.Size + Vector3.One * 5 * size;
				continue;
			}
			float radius = part.Radius * build * Metre * size;
			var capsule = body.AddComponent<CapsuleCollider>();
			capsule.Radius = radius;
			if ( part.Parent < 0 )
			{
				capsule.Start = Vector3.Lerp( Rest( Bone( HumanBones.LeftThigh ) ), Rest( Bone( HumanBones.RightThigh ) ), 0.25f );
				capsule.End = Vector3.Lerp( Rest( Bone( HumanBones.LeftThigh ) ), Rest( Bone( HumanBones.RightThigh ) ), 0.75f );
			}
			else if ( part.End == part.Bone )
			{
				capsule.Start = restRot[bone].Inverse * Vector3.Up * radius * 0.4f;
				capsule.End = restRot[bone].Inverse * Vector3.Up * radius * 1.1f;
			}
			else
			{
				var end = Bone( part.End ) is var to and >= 0 ? Rest( to ) : restRot[bone].Inverse * Vector3.Forward * radius * 2;
				// The joints stay free of the shapes, or bent ones would push each other apart.
				capsule.Start = end * 0.15f;
				capsule.End = end * 0.85f;
			}
			if ( part.Bone != HumanBones.Chest ) continue;
			// What a robot carries on its back is solid too, or it would sink into the ground.
			for ( int b = 0; b < count; b++ )
			{
				var off = restPos[b] - restPos[bone];
				if ( partOf[b] >= 0 || off.x > -0.2f * build || off.Length > 0.6f * build || !OnChest( b ) ) continue;
				if ( carried is null || b >= carried.Length || carried[b] is not { } box ) continue; // nothing there on this body
				var knob = body.AddComponent<SphereCollider>();
				knob.Radius = Math.Clamp( MathF.Min( box.Size.x, MathF.Min( box.Size.y, box.Size.z ) ) * 0.4f, 1, 5 ) * size;
				knob.Center = Rest( b ) + restRot[bone].Inverse * (restRot[b] * box.Center) * size;
			}

			bool OnChest( int b )
			{
				while ( b >= 0 && partOf[b] < 0 ) b = skeleton.Parent[b];
				return b == bone;
			}
		}

		for ( int i = 1; i < parts.Length; i++ ) Join( i );

		void Join( int i )
		{
			var part = parts[i];
			int bone = at[i], onto = at[part.Parent];
			var end = Bone( part.End );
			// The frame turns about its up: a limb's own length for a joint that swings, the hinge for one that bends.
			var along = part.End == part.Bone || end < 0 ? Vector3.Up : (restPos[end] - restPos[bone]).Normal;
			Rotation frame, middle;
			Joint joint;
			if ( part.Link == Link.Bend )
			{
				var above = (restPos[bone] - restPos[onto]).Normal;
				var hinge = Vector3.Cross( along, above ).Normal; // this way round, bending further counts up
				float bent = above.Angle( along );
				frame = middle = Rotation.LookAt( along, hinge );
				var bend = bodies[i].AddComponent<HingeJoint>( false );
				bend.LimitEnabled = true;
				bend.MinAngle = -bent;
				bend.MaxAngle = part.Limit - bent;
				bend.Friction = 0.05f;
				joint = bend;
			}
			else
			{
				var across = MathF.Abs( along.y ) > 0.9f ? Vector3.Forward : Vector3.Left;
				frame = Rotation.LookAt( Vector3.Cross( across, along ).Normal, along );
				middle = Rotation.FromAxis( Vector3.Left, -part.Lean ) * frame;
				var swing = bodies[i].AddComponent<BallJoint>( false );
				swing.SwingLimitEnabled = swing.TwistLimitEnabled = true;
				// A clip can take a joint further than these allow. Starting outside them would fling the body away.
				Rotation mine = rot[bone] * restRot[bone].Inverse * frame, theirs = rot[onto] * restRot[onto].Inverse * middle;
				float swung = mine.Up.Angle( theirs.Up );
				float turned = (Rotation.FromToRotation( mine.Up, theirs.Up ) * mine).Forward.Angle( theirs.Forward );
				swing.SwingLimit = new Vector2( 0, MathF.Min( MathF.Max( part.Limit, swung + 5 ), 175 ) );
				float twist = MathF.Min( MathF.Max( part.Twist, turned + 5 ), 175 );
				swing.TwistLimit = new Vector2( -twist, twist );
				swing.Friction = 0.05f;
				joint = swing;
			}
			joint.Body = bodies[part.Parent].GameObject;
			joint.EnableCollision = false;
			joint.Attachment = Joint.AttachmentMode.LocalFrames;
			joint.LocalFrame1 = new Transform( Vector3.Zero, restRot[bone].Inverse * frame );
			// Where they meet is taken from the pose, which moves shoulders and hips a little.
			joint.LocalFrame2 = new Transform( rot[onto].Inverse * (pos[bone] - pos[onto]) * Metre * size, restRot[onto].Inverse * middle );
			joint.Enabled = true;
		}

		if ( !weapon.IsValid() ) return;
		var shape = new BBox();
		bool any = false;
		foreach ( var renderer in weapon.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( renderer.Model is not { } model ) continue;
			var box = model.Bounds.Transform( weapon.WorldTransform.WithScale( 1 ).ToLocal( renderer.WorldTransform ) );
			shape = any ? shape.AddBBox( box ) : box;
			any = true;
		}
		if ( !any ) return;
		gun = Body( 4, weapon.WorldTransform.WithScale( 1 ).Add( Vector3.Up * lift, true ), hand >= 0 ? speeds[hand] : Vector3.Zero );
		var solid = gun.AddComponent<BoxCollider>();
		solid.Center = shape.Center;
		solid.Scale = shape.Size;
	}

	public static bool IsHuman( TigerSkeleton skeleton ) => Human.All( x => Array.IndexOf( skeleton.NameHash, x.Bone ) >= 0 );

	Rigidbody Body( float mass, Transform at, Vector3 speed )
	{
		var piece = new GameObject( holder, true, "piece" ) { NetworkMode = NetworkMode.Never };
		piece.Tags.Add( "ragdoll" );
		piece.WorldTransform = at;
		var body = piece.AddComponent<Rigidbody>();
		body.MassOverride = mass;
		body.LinearDamping = 0.1f;
		body.AngularDamping = 0.4f;
		body.Velocity = speed.ClampLength( 400 );
		return body;
	}

	static void Slow( Rigidbody body )
	{
		if ( !body.IsValid() || body.Sleeping ) return;
		if ( body.Velocity.Length > Fastest ) body.Velocity = body.Velocity.ClampLength( Fastest );
		if ( body.AngularVelocity.Length > 20 ) body.AngularVelocity = body.AngularVelocity.ClampLength( 20 );
	}

	/// <summary>Puts the pose where the bodies are.</summary>
	public void Read( Transform place, Rotation[] rot, Vector3[] pos, GameObject weapon, float dt )
	{
		age += dt;
		// Pieces caught in a wall are pushed out with any force it takes; nothing that falls is this fast.
		foreach ( var body in bodies ) Slow( body );
		Slow( gun );
		// If it had to be lifted out of the ground, that shows as a quick rise instead of a jump.
		var below = Vector3.Down * lift * MathF.Max( 0, 1 - age / 0.15f );
		for ( int b = 0; b < skeleton.Count; b++ )
		{
			int p = skeleton.Parent[b];
			if ( partOf[b] is var part and >= 0 && bodies[part].IsValid() )
			{
				var local = place.ToLocal( bodies[part].WorldTransform.Add( below, true ) );
				(rot[b], pos[b]) = (local.Rotation, local.Position / Metre);
			}
			else if ( p < 0 ) (rot[b], pos[b]) = (localRot[b], localPos[b]);
			else (rot[b], pos[b]) = (rot[p] * localRot[b], pos[p] + rot[p] * localPos[b]);
		}
		if ( weapon.IsValid() && gun.IsValid() ) weapon.WorldTransform = gun.WorldTransform.Add( below, true ).WithScale( weapon.WorldScale );
	}

	public void Dispose() { if ( holder.IsValid() ) holder.Destroy(); }
}

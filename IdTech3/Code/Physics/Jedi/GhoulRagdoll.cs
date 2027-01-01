namespace IdTech3.jedi;
/// <summary>Generated skeletal physics. All body binds and joint anchors are model-space derived.</summary>
public static partial class GhoulRagdoll
{
	public sealed record Part( int Bone, int Parent, Transform Bind, Vector3 Start, Vector3 End, float Radius, float Mass, bool Hinge = false, float Swing = 45, float TwistMin = -30, float TwistMax = 30, Vector3? Axis = null, Vector3[][] Hulls = null );
	public sealed record Plan( string Profile, Part[] Parts, bool Mechanical = false );
	private static readonly string[] HumanoidBones = ["pelvis", "lower_lumbar", "thoracic", "cranium", "rhumerus", "rradius", "lhumerus", "lradius", "rfemuryz", "rtibia", "rtalus", "lfemuryz", "ltibia", "ltalus"];
	public static Plan Create( GlaSkeleton skeleton, GlmMesh.Surface[] surfaces, string source = null )
	{
		source ??= skeleton.SourcePath;
		if ( GhoulPhysicsProfiles.IsRigid( source ) )
			return new Plan( "Rigid", Array.Empty<Part>() );
		var profile = GhoulPhysicsProfiles.Find( source, skeleton );
		if ( profile != null )
			return Fitted( skeleton, surfaces, profile );
		var names = skeleton.Bones.Select( ( b, i ) => (b.Name, i) ).ToDictionary( p => p.Name, p => p.i, StringComparer.OrdinalIgnoreCase );
		return HumanoidBones.Concat( new[] { "upper_lumbar", "cervical", "rhand", "lhand" } ).All( names.ContainsKey ) ? Human( skeleton, names ) : Generic( skeleton, surfaces );
	}

	private static Transform BoneBind( GlaSkeleton skeleton, int index )
	{
		var bind = skeleton.Bones[index].Bind;
		return new Transform( GhoulCharacter.ModelRotation * bind.Position, GhoulCharacter.ModelRotation * bind.Rotation );
	}

	private static Plan Human( GlaSkeleton skeleton, Dictionary<string, int> names )
	{
		var parts = new List<Part>();
		Vector3 P( string name ) => BoneBind( skeleton, names[name] ).Position;
		float scale = (P( "cranium" ) - P( "pelvis" )).Length / 24.0128f;
		void Add( string bone, string parent, Vector3 start, Vector3 end, float radius, float mass, bool hinge = false, float swing = 45, float twistMin = -30, float twistMax = 30, Vector3? axis = null )
		{
			var bind = BoneBind( skeleton, names[bone] );
			parts.Add( new Part( names[bone], parent == null ? -1 : parts.FindIndex( p => p.Bone == names[parent] ), bind, bind.Rotation.Inverse * (start - bind.Position), bind.Rotation.Inverse * (end - bind.Position), radius * scale, mass, hinge, swing, twistMin, twistMax, axis ) );
		}

		Add( "pelvis", null, P( "rfemurYZ" ), P( "lfemurYZ" ), 3.8f, 14 );
		Add( "lower_lumbar", "pelvis", P( "lower_lumbar" ), P( "upper_lumbar" ), 4.0f, 9, swing: 25, twistMin: -20, twistMax: 20 );
		Add( "thoracic", "lower_lumbar", P( "upper_lumbar" ), P( "cervical" ) - Vector3.Up * scale, 4.5f, 20, swing: 25, twistMin: -20, twistMax: 20 );
		Add( "cranium", "thoracic", P( "cranium" ), P( "cranium" ) + Vector3.Up * (3.2f * scale), 3.6f, 5, swing: 40, twistMin: -50, twistMax: 50 );
		foreach ( string side in new[]
		{
			"r",
			"l"
		}

		)
		{
			Add( side + "humerus", "thoracic", P( side + "humerus" ), P( side + "radius" ), 2.15f, 2.5f, swing: 80, twistMin: -65, twistMax: 65 );
			// Finger bones in this rig are siblings of the hand under the radius. Keep the wrist rigid to avoid stretching fingers.
			var hand = P( side + "hand" );
			var elbow = P( side + "radius" );
			Add( side + "radius", side + "humerus", elbow, hand + (hand - elbow).Normal * (2.0f * scale), 1.65f, 2, hinge: true, twistMin: -5, twistMax: 140, axis: -Vector3.Left );
		}

		foreach ( string side in new[]
		{
			"r",
			"l"
		}

		)
		{
			Add( side + "femuryz", "pelvis", P( side + "femuryz" ), P( side + "tibia" ), 3.0f, 8, swing: 55, twistMin: -30, twistMax: 30 );
			Add( side + "tibia", side + "femuryz", P( side + "tibia" ), P( side + "talus" ), 2.15f, 4, hinge: true, twistMin: -3, twistMax: 135, axis: Vector3.Left );
			var ankle = P( side + "talus" );
			Add( side + "talus", side + "tibia", ankle - Vector3.Up * (2 * scale), ankle + new Vector3( 3.5f, 0, -2 ) * scale, 1.9f, 1, swing: 25, twistMin: -20, twistMax: 20 );
		}

		float total = parts.Sum( p => p.Mass );
		return new Plan( "Humanoid", parts.Select( p => p with { Mass = p.Mass * 80 / total } ).ToArray() );
	}

	private static Plan Generic( GlaSkeleton skeleton, GlmMesh.Surface[] surfaces )
	{
		var all = surfaces.SelectMany( s => s.Vertices ).ToArray();
		var count = new int[skeleton.Bones.Length];
		foreach ( var v in all )
			count[v.Bones[Array.IndexOf( v.Weights, v.Weights.Max() )]]++;
		var selected = Enumerable.Range( 0, count.Length ).Where( i => count[i] >= 12 ).OrderByDescending( i => count[i] ).Take( 12 ).ToHashSet();
		if ( selected.Count < 2 )
			return new Plan( "SingleBody", Array.Empty<Part>() );
		// The lowest common ancestor keeps the selected bodies in one connected tree.
		int common = selected.First();
		bool IsAncestor( int ancestor, int bone )
		{
			for ( int i = bone; i >= 0; i = skeleton.Bones[i].Parent )
				if ( i == ancestor )
					return true;
			return false;
		}

		while ( common >= 0 && !selected.All( i => IsAncestor( common, i ) ) )
			common = skeleton.Bones[common].Parent;
		if ( common < 0 )
			return new Plan( "SingleBody", Array.Empty<Part>() );
		selected.Add( common );
		var groups = selected.ToDictionary( i => i, _ => new List<Vector3>() );
		foreach ( var v in all )
		{
			int owner = v.Bones[Array.IndexOf( v.Weights, v.Weights.Max() )];
			while ( owner >= 0 && !selected.Contains( owner ) )
				owner = skeleton.Bones[owner].Parent;
			if ( owner >= 0 )
				groups[owner].Add( GhoulCharacter.ModelRotation * v.Position );
		}

		var parts = new List<Part>();
		foreach ( int bone in skeleton.Order.Where( selected.Contains ) )
		{
			int parent = skeleton.Bones[bone].Parent;
			while ( parent >= 0 && !selected.Contains( parent ) )
				parent = skeleton.Bones[parent].Parent;
			var points = groups[bone];
			var pivot = BoneBind( skeleton, bone ).Position;
			var bounds = points.Count > 0 ? BBox.FromPoints( points ) : new BBox( pivot - Vector3.One, pivot + Vector3.One );
			var size = bounds.Size;
			var center = bounds.Center;
			var dimensions = new[]
			{
				(size.x, Vector3.Forward),
				(size.y, Vector3.Left),
				(size.z, Vector3.Up)
			}.OrderByDescending( p => p.Item1 ).ToArray();
			float radius = MathF.Max( 0.5f, MathF.Min( dimensions[1].Item1, dimensions[2].Item1 ) * 0.4f );
			radius = MathF.Min( radius, MathF.Max( dimensions[0].Item1 * 0.3f, 0.5f ) );
			var offset = dimensions[0].Item2 * MathF.Max( 0, dimensions[0].Item1 * 0.5f - radius );
			// Keep body bind exactly bone-aligned. Shape offsets belong in body-local geometry so CopyBonesFrom preserves joints.
			var bind = BoneBind( skeleton, bone );
			parts.Add( new Part( bone, parent < 0 ? -1 : parts.FindIndex( p => p.Bone == parent ), bind, bind.Rotation.Inverse * (center - offset - bind.Position), bind.Rotation.Inverse * (center + offset - bind.Position), radius, Math.Clamp( points.Count / 100f, 1, 15 ), Swing: 40, TwistMin: -30, TwistMax: 30 ) );
		}

		float total = parts.Sum( p => p.Mass );
		float height = BBox.FromPoints( all.Select( v => v.Position ) ).Size.z;
		float mass = Math.Clamp( 80 * MathF.Pow( height / 64, 3 ), 10, 500 );
		return new Plan( "Generic", parts.Select( p => p with { Mass = p.Mass * mass / total } ).ToArray() );
	}

	public static bool Add( ModelBuilder builder, GlaSkeleton skeleton, GlmMesh.Surface[] surfaces, string source = null )
	{
		var plan = Create( skeleton, surfaces, source );
		if ( plan.Parts.Length < 2 )
			return false;
		foreach ( var part in plan.Parts )
		{
			var body = builder.AddBody( part.Mass, Surface.FindByName( plan.Mechanical ? "metal" : "flesh" ), skeleton.Bones[part.Bone].Name );
			bool fitted = plan.Profile is not "Humanoid" and not "Generic";
			body.SetBindPose( part.Bind ).SetDamping( fitted ? .3f : .15f, fitted ? 2f : .8f ).SetInertiaScale( fitted ? 3f : 1f );
			// Pull segment ends inward; connected bodies share anchors, not whole overlapping capsules.
			var delta = part.End - part.Start;
			float inset = MathF.Min( delta.Length * 0.15f, part.Radius * 0.35f );
			if ( part.Hulls?.Length > 0 )
			{
				var simplify = new PhysicsBodyBuilder.HullSimplify
				{
					Method = PhysicsBodyBuilder.SimplifyMethod.IFR,
					MaxVerts = 64,
					MaxFaces = 128,
					MaxEdges = 192,
					AngleTolerance = 5,
					DistanceTolerance = .1f
				};
				foreach ( var hull in part.Hulls )
					body.AddHull( hull, simplify: simplify );
			}
			else
				body.AddCapsule( new Capsule( part.Start + delta.Normal * inset, part.End - delta.Normal * inset, part.Radius ) );
		}

		for ( int i = 0; i < plan.Parts.Length; i++ )
		{
			var child = plan.Parts[i];
			if ( child.Parent < 0 )
				continue;
			var parent = plan.Parts[child.Parent];
			var anchor = BoneBind( skeleton, child.Bone ).Position;
			var direction = child.Axis ?? (child.Bind.Rotation * (child.End - child.Start)).Normal;
			if ( direction.LengthSquared < 0.5f )
				direction = Vector3.Up;
			var rotation = Rotation.LookAt( direction, MathF.Abs( direction.z ) < 0.95f ? Vector3.Up : Vector3.Forward );
			var world = new Transform( anchor, rotation );
			var frame1 = GlaSkeleton.Relative( parent.Bind, world );
			var frame2 = GlaSkeleton.Relative( child.Bind, world );
			if ( child.Swing == 0 && child.TwistMin == 0 && child.TwistMax == 0 )
				builder.AddFixedJoint( child.Parent, i, frame1, frame2, collision: false );
			else if ( child.Hinge )
				builder.AddHingeJoint( child.Parent, i, frame1, frame2, collision: false ).WithTwistLimit( child.TwistMin, child.TwistMax ).WithFriction( 0.05f );
			else
				builder.AddBallJoint( child.Parent, i, frame1, frame2, collision: false ).WithSwingLimit( child.Swing ).WithTwistLimit( child.TwistMin, child.TwistMax ).WithFriction( 0.05f );
		}

		return true;
	}
}

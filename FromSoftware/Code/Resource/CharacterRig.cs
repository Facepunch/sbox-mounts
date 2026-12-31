using System;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>Builds animated models around a Havok skeleton.</summary>
static class CharacterRig
{
	const float FrameRate = 30;

	/// <summary>
	/// Adds the bones, each with a box around what <paramref name="model"/> has on it. While something is animated, the
	/// engine only draws it when one of these boxes is in view, and without them each is a point at the joint.
	/// </summary>
	public static void AddBones( ModelBuilder builder, HavokSkeleton skeleton, Flver model = null, byte[] bones = null )
	{
		var rest = RestPose( skeleton );
		var boxes = model is null ? null : BoxesOf( model, bones, rest );
		for ( var i = 0; i < rest.Length; i++ )
			builder.AddBone( skeleton.Names[i], rest[i].Position, rest[i].Rotation, boxes?[i] ?? BBox.FromPositionAndSize( Vector3.Zero, LimbSize * 2 ), skeleton.Parents[i] >= 0 ? skeleton.Names[skeleton.Parents[i]] : null );
	}

	/// <summary>How thick limbs are around their bones at most, where the model is not known.</summary>
	const float LimbSize = 10;

	static BBox?[] BoxesOf( Flver model, byte[] bones, Transform[] rest )
	{
		var boxes = new BBox?[rest.Length];
		foreach ( var vertex in model.Meshes.SelectMany( x => x.Vertices ) )
		{
			var place = Space.Position( vertex.Position );
			Add( vertex.Bones.A, vertex.Weights.x, place );
			Add( vertex.Bones.B, vertex.Weights.y, place );
			Add( vertex.Bones.C, vertex.Weights.z, place );
			Add( vertex.Bones.D, vertex.Weights.w, place );
		}

		return boxes;

		void Add( int bone, float weight, Vector3 place )
		{
			if ( weight <= 0 || (uint)bone >= (uint)bones.Length || bones[bone] >= rest.Length ) return;
			ref var box = ref boxes[bones[bone]];
			var local = rest[bones[bone]].PointToLocal( place );
			box = box is { } some ? some.AddPoint( local ) : new BBox( local, local );
		}
	}

	/// <summary>
	/// The skeleton's bone for each of a model's. Pouches, straps and the like hang off bones the
	/// skeleton lacks, so they follow the nearest one it has.
	/// </summary>
	public static int[] MatchBones( HavokSkeleton skeleton, Flver model )
	{
		var bones = new int[model.Bones.Length];
		var fallback = Math.Max( 0, Array.IndexOf( skeleton.Names, "Pelvis" ) );
		for ( var i = 0; i < bones.Length; i++ )
		{
			var match = -1;
			for ( var bone = i; bone >= 0 && match < 0; bone = model.Bones[bone].Parent )
				match = Array.IndexOf( skeleton.Names, model.Bones[bone].Name );
			bones[i] = Math.Max( 0, match < 0 ? fallback : match );
		}

		return bones;
	}

	/// <summary>
	/// The same for vertices, which only have a byte for each. What is beyond moves with its parent, see <see cref="Arrange"/>.
	/// </summary>
	public static byte[] MapBones( HavokSkeleton skeleton, Flver model ) => [.. MatchBones( skeleton, model ).Select( x =>
	{
		while ( x > byte.MaxValue ) x = skeleton.Parents[x];
		return (byte)Math.Max( 0, x );
	} )];

	/// <summary>
	/// The largest characters have more bones than vertices can point at. Those that the model hangs on come first then, with all
	/// before them. If even they are too many, the ends that move the least of it go with the bone before.
	/// </summary>
	public static HavokSkeleton Arrange( HavokSkeleton skeleton, Flver model )
	{
		const int Most = byte.MaxValue + 1;
		var count = skeleton.Names.Length;
		if ( count <= Most ) return skeleton;
		var bones = MatchBones( skeleton, model );
		var weights = new float[count];
		foreach ( var vertex in model.Meshes.SelectMany( x => x.Vertices ) )
		{
			Add( vertex.Bones.A, vertex.Weights.x );
			Add( vertex.Bones.B, vertex.Weights.y );
			Add( vertex.Bones.C, vertex.Weights.z );
			Add( vertex.Bones.D, vertex.Weights.w );
		}

		// Children come after their parents, so going backwards everyone knows who depends on them
		var isNeeded = weights.Select( x => x > 0 ).ToArray();
		var children = new int[count];
		for ( var i = count - 1; i >= 0; i-- )
			if ( isNeeded[i] && skeleton.Parents[i] is >= 0 and var parent )
			{
				isNeeded[parent] = true;
				children[parent]++;
			}

		for ( var left = isNeeded.Count( x => x ); left > Most; left-- )
		{
			var least = Enumerable.Range( 0, count ).Where( x => isNeeded[x] && children[x] == 0 ).MinBy( x => weights[x] );
			isNeeded[least] = false;
			if ( skeleton.Parents[least] is not (>= 0 and var parent) ) continue;
			children[parent]--;
			weights[parent] += weights[least];
		}

		var all = Enumerable.Range( 0, count ).ToArray();
		return skeleton.Arrange( [.. all.Where( x => isNeeded[x] ), .. all.Where( x => !isNeeded[x] )] );

		void Add( int bone, float weight )
		{
			if ( weight > 0 && (uint)bone < (uint)bones.Length ) weights[bones[bone]] += weight;
		}
	}

	/// <summary>Reads the skeleton of an archive of animations, and finds those by their names.</summary>
	public static (HavokSkeleton Skeleton, Dictionary<string, Bnd3.Entry> Clips) ReadFiles( ArchiveData archive )
	{
		var files = ReadClips( archive );
		if ( !files.Remove( "skeleton", out var frame ) ) throw new InvalidDataException( "It is missing" );
		return (HavokSkeleton.Read( archive.Slice( frame.Offset, frame.Size ).ToArray() ), files);
	}

	/// <summary>Finds the animations of an archive by their names.</summary>
	public static Dictionary<string, Bnd3.Entry> ReadClips( ArchiveData archive ) => Bnd3.Read( archive ).Where( x => x.Name.EndsWith( ".hkx", StringComparison.OrdinalIgnoreCase ) )
		.DistinctBy( NameOf ).ToDictionary( NameOf, StringComparer.OrdinalIgnoreCase );

	static string NameOf( Bnd3.Entry entry ) => System.IO.Path.GetFileNameWithoutExtension( entry.Name[(entry.Name.LastIndexOf( '\\' ) + 1)..] ).ToLowerInvariant();

	/// <summary>Adds all animations that can be read. <paramref name="loops"/> tells by the number of one whether it goes on and on.</summary>
	public static void AddClips( ModelBuilder builder, HavokSkeleton skeleton, ArchiveData archive, Dictionary<string, Bnd3.Entry> files, Func<int, bool> loops, string owner )
	{
		var failed = new List<string>();
		string reason = null;
		foreach ( var (name, file) in files.OrderBy( x => x.Key, StringComparer.Ordinal ) )
		{
			try
			{
				var isLoop = int.TryParse( name.AsSpan( name.IndexOf( '_' ) + 1 ), out var number ) && loops( number );
				AddClip( builder, skeleton, name, HavokAnimation.Read( archive.Slice( file.Offset, file.Size ).ToArray() ), isLoop );
			}
			catch ( Exception e )
			{
				failed.Add( name );
				reason ??= e.Message;
			}
		}

		if ( failed.Count > 0 ) Log.Warning( $"{failed.Count} of {files.Count} animations of {owner} are missing, such as {failed[0]}: {reason}" );
	}

	static void AddClip( ModelBuilder builder, HavokSkeleton skeleton, string name, HavokAnimation animation, bool loops )
	{
		// First, so that one that fails leaves no empty animation behind
		var poses = Poses( skeleton, animation );
		var output = builder.AddAnimation( name, FrameRate ).WithLooping( loops );
		foreach ( var pose in poses ) output.AddFrame( pose );
	}

	/// <summary>Where every bone is in each frame of an animation, relative to its parent.</summary>
	static Transform[][] Poses( HavokSkeleton skeleton, HavokAnimation animation )
	{
		var result = new Transform[animation.Frames.Length][];
		var places = new int[skeleton.Names.Length];
		for ( var i = 0; i < places.Length; i++ ) places[skeleton.NumberOf( i )] = i;
		for ( var number = 0; number < result.Length; number++ )
		{
			var frame = animation.Frames[number];
			var pose = result[number] = new Transform[skeleton.Names.Length];
			for ( var i = 0; i < pose.Length; i++ ) pose[i] = Convert( skeleton.Pose[i] );
			for ( var track = 0; track < frame.Length; track++ )
			{
				var bone = animation.TrackBones[track];
				if ( (uint)bone < (uint)pose.Length ) pose[places[bone]] = Convert( frame[track] );
			}
		}

		return result;
	}

	/// <summary>
	/// Takes over where a model has its bones. Rats, dogs, dragons and others were modeled standing elsewhere than their skeleton does,
	/// and their limbs would fold the wrong way around the skeleton's joints.
	/// </summary>
	public static HavokSkeleton Bind( HavokSkeleton skeleton, Flver model )
	{
		// The model also lists bones that nothing hangs on, all of them at its middle
		var isUsed = new bool[model.Bones.Length];
		foreach ( var vertex in model.Meshes.SelectMany( x => x.Vertices ) )
		{
			Use( vertex.Bones.A, vertex.Weights.x );
			Use( vertex.Bones.B, vertex.Weights.y );
			Use( vertex.Bones.C, vertex.Weights.z );
			Use( vertex.Bones.D, vertex.Weights.w );
		}

		var world = new Transform[skeleton.Pose.Length];
		for ( var i = 0; i < world.Length; i++ )
		{
			var local = Convert( skeleton.Pose[i] );
			world[i] = skeleton.Parents[i] >= 0 ? world[skeleton.Parents[i]].ToWorld( local ) : local;
			var bone = Array.FindIndex( model.Bones, x => x.Name == skeleton.Names[i] );
			if ( bone >= 0 && isUsed[bone] && Numerics.Matrix4x4.Decompose( model.Bones[bone].World, out _, out var rotation, out var position ) ) world[i] = Convert( (position, rotation) );
		}

		return skeleton with { Bind = world };

		void Use( int bone, float weight )
		{
			if ( weight > 0 ) for ( ; (uint)bone < (uint)isUsed.Length && !isUsed[bone]; bone = model.Bones[bone].Parent ) isUsed[bone] = true;
		}
	}

	public static Transform[] RestPose( HavokSkeleton skeleton )
	{
		if ( skeleton.Bind is { } bind ) return bind;
		var world = new Transform[skeleton.Pose.Length];
		for ( var i = 0; i < world.Length; i++ )
		{
			var local = Convert( skeleton.Pose[i] );
			world[i] = skeleton.Parents[i] >= 0 ? world[skeleton.Parents[i]].ToWorld( local ) : local;
		}

		return world;
	}

	static Transform Convert( (Numerics.Vector3 Position, Numerics.Quaternion Rotation) bone ) =>
		new( Space.Position( bone.Position ), Space.Rotation( bone.Rotation ) );
}

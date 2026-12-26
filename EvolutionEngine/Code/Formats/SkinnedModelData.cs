using System;
using System.Buffers.Binary;
using Matrix4x4 = System.Numerics.Matrix4x4;
using Quaternion = System.Numerics.Quaternion;

namespace EvolutionEngine.Formats;

/// <summary>A bone, relative to its parent, in the game's space. The root's parent is -1.</summary>
/// <param name="Scale">How much the rig is scaled where the bone is. It is already part of Position, but not of positions in animations.</param>
internal readonly record struct SkinnedBone( string Name, int Parent, Vector3 Position, Vector4 Rotation, float Scale );

/// <summary>A model with a skeleton. The geometry is stored like that of a static model, with bone indices and weights added.</summary>
internal sealed class SkinnedModelData
{
	public const int LodCount = 5;
	public const int VertexSize = 32;
	const int InverseBindSize = 48;
	const int BoneSize = 40;
	const int MorphVertexSize = 8;

	/// <summary>What the physics settings always start with, between the parts and the collision shapes: 8 and 10.</summary>
	static ReadOnlySpan<byte> PhysicsSettings => [0, 0, 0, 0x41, 0, 0, 0x20, 0x41];

	/// <param name="Bones">The skeleton's bones that the part's vertices refer to.</param>
	public readonly record struct Part( int[] LodStarts, int[] LodCounts, int[] Bones );

	public Vector3 BoundsMin { get; private init; }
	public Vector3 BoundsMax { get; private init; }
	/// <summary>Parents come before their children.</summary>
	public List<SkinnedBone> Bones { get; private init; }
	/// <summary>The bones that vertices are attached to, with 3x4 matrices from the model's space to the bone's.</summary>
	public int[] SkinBones { get; private init; }
	public float[] InverseBinds { get; private init; }
	public List<Part> Parts { get; private init; }
	public List<CollisionShape> Collision { get; private init; }
	/// <summary>One material name per part, relative to the model's folder.</summary>
	public List<string> Materials { get; private init; }
	/// <summary>As in a static model for the first 24 bytes, then four bone indices and three 10-bit weights.</summary>
	public byte[] Vertices { get; private init; }
	public int[] Indices { get; private init; }
	/// <summary>Size of the morph targets, which are not read.</summary>
	public int MorphSize { get; private init; }

	/// <summary>The largest coordinate on each axis, which the 16-bit positions are relative to.</summary>
	public Vector3 Scale => LargestCoordinates( BoundsMin, BoundsMax );

	static Vector3 LargestCoordinates( Vector3 min, Vector3 max )
		=> new( MathF.Max( MathF.Abs( min.x ), MathF.Abs( max.x ) ), MathF.Max( MathF.Abs( min.y ), MathF.Abs( max.y ) ), MathF.Max( MathF.Abs( min.z ), MathF.Abs( max.z ) ) );

	public static SkinnedModelData Read( ReadOnlySpan<byte> header, ReadOnlySpan<byte> body, ReadOnlySpan<byte> full )
	{
		var reader = new AssetReader( header );
		var asset = AssetHeader.Read( ref reader );
		if ( asset.Type != AssetType.SkinnedModel ) throw new NotSupportedException( $"Model type {asset.Type} is not supported" );
		reader.Skip( 48 );
		ModelData.SkipPhysicsReference( ref reader );
		reader.Skip( 44 );
		var min = ModelData.ReadVector( ref reader );
		var max = ModelData.ReadVector( ref reader );

		var skinNames = new string[reader.Count( 4 )];
		for ( int i = 0; i < skinNames.Length; i++ ) skinNames[i] = reader.String();
		int indexCount = reader.Int32();
		if ( reader.Int32() != skinNames.Length ) throw new InvalidDataException( "Skin bone counts differ" );
		int vertexCount = reader.Int32();
		reader.Skip( 4 + 19 );
		int bodyVertices = reader.Int32(), bodyIndices = reader.Int32();
		if ( full.IsEmpty ) (bodyVertices, bodyIndices) = (vertexCount, indexCount);
		reader.Skip( 37 );

		var names = new string[reader.Count( 8 )];
		var parents = new int[names.Length];
		for ( int i = 0; i < names.Length; i++ )
		{
			names[i] = reader.String();
			parents[i] = reader.UInt16();
			if ( i == 0 ) parents[i] = -1;
			reader.Skip( 2 ); // number of descendants
			if ( parents[i] >= i ) throw new InvalidDataException( "Bone comes before its parent" );
		}

		int poseCount = reader.Count( 92 );
		for ( int i = 0; i < poseCount; i++ )
		{
			reader.Skip( 16 );
			reader.String();
			reader.Skip( 76 );
		}
		reader.Skip( 26 );
		int animationSize = reader.Int32(), poseSize = 0;
		if ( animationSize < 0 ) throw new InvalidDataException( "Bad animation size" );
		for ( int i = 0; i < poseCount; i++ )
		{
			for ( int k = 0; k < 3; k++ )
				if ( reader.Int32() != names.Length ) throw new InvalidDataException( "Bone counts differ" );
			poseSize += names.Length * (BoneSize + 4) + reader.Count() * 4;
		}
		reader.Skip( 8 );

		var lods = new (int[] Starts, int[] Counts)[reader.Count( 32 )];
		for ( int i = 0; i < lods.Length; i++ )
		{
			reader.Skip( 32 ); // bounds
			reader.String();
			lods[i] = (new int[LodCount], new int[LodCount]);
			for ( int lod = 0; lod < LodCount; lod++ ) lods[i].Starts[lod] = reader.Int32();
			for ( int lod = 0; lod < LodCount; lod++ ) lods[i].Counts[lod] = reader.Int32();
			for ( int lod = 0; lod < LodCount; lod++ )
				if ( lods[i].Starts[lod] < 0 || lods[i].Counts[lod] < 0 || (long)lods[i].Starts[lod] + lods[i].Counts[lod] > indexCount ) throw new InvalidDataException( "Part out of range" );
			reader.Skip( 52 );
		}
		reader.Skip( reader.Count( 2 ) * 2 );
		int morphCount = reader.Count( 4 );
		for ( int i = 0; i < morphCount; i++ )
		{
			reader.String();
			reader.Skip( 4 );
		}

		// Rigid models can name a skin bone that is not in the skeleton. Their vertices follow the root.
		var skinBones = skinNames.Select( x => Math.Max( Array.IndexOf( names, x ), 0 ) ).ToArray();
		if ( reader.Int32() != lods.Length ) throw new InvalidDataException( "Part counts differ" );
		var parts = new List<Part>();
		foreach ( var (starts, counts) in lods )
		{
			var bones = new int[reader.Count( 4 )];
			for ( int i = 0; i < bones.Length; i++ )
			{
				int bone = reader.Int32();
				if ( (uint)bone >= skinBones.Length ) throw new InvalidDataException( "Part refers to a missing bone" );
				bones[i] = skinBones[bone];
			}
			parts.Add( new( starts, counts, bones ) );
		}

		if ( morphCount > 0 ) SkipMorphs( ref reader );
		else reader.Skip( 15 );
		reader.Skip( 36 );
		ModelData.SkipPhysicsReference( ref reader );
		int collisionSize = 0;
		var collision = new List<CollisionShape>();
		for ( int i = reader.Count( 80 ); i > 0; i-- )
		{
			collision.Add( CollisionShape.ReadHeader( ref reader ) );
			collisionSize += collision[^1].DataSize;
		}
		for ( int i = reader.Count( 4 ); i > 0; i-- ) reader.String(); // messages of the game's importer
		if ( reader.Left != 0 ) throw new InvalidDataException( $"Header has {reader.Left} bytes left" );

		int fullVertices = vertexCount - bodyVertices, fullIndices = indexCount - bodyIndices;
		int bindStart = collisionSize + 2;
		int boneStart = bindStart + skinNames.Length * InverseBindSize + animationSize;
		int vertexStart = boneStart + poseSize;
		int indexStart = body.Length - bodyIndices * 2;
		int morphSize = indexStart - vertexStart - bodyVertices * VertexSize;
		if ( morphSize < 0 || (morphSize == 0) != (morphCount == 0) || morphSize % MorphVertexSize != 0 || full.Length != fullVertices * VertexSize + fullIndices * 2 )
			throw new InvalidDataException( $"Model data does not fit its header ({morphSize} bytes left)" );

		int shapeStart = 0;
		foreach ( var shape in collision )
		{
			shape.ReadData( body.Slice( shapeStart, shape.DataSize ) );
			shapeStart += shape.DataSize;
		}

		var bindData = body.Slice( bindStart, skinNames.Length * InverseBindSize );
		var inverseBinds = new float[bindData.Length / sizeof( float )];
		for ( int i = 0; i < inverseBinds.Length; i++ ) inverseBinds[i] = BinaryPrimitives.ReadSingleLittleEndian( bindData[(i * sizeof( float ))..] );
		var indices = new int[indexCount];
		ModelData.ReadIndices( body[indexStart..], indices.AsSpan( 0, bodyIndices ), vertexCount );
		ModelData.ReadIndices( full[(fullVertices * VertexSize)..], indices.AsSpan( bodyIndices ), vertexCount );
		byte[] vertices = [.. body.Slice( vertexStart, bodyVertices * VertexSize ), .. full[..(fullVertices * VertexSize)]];
		if ( morphCount > 0 ) OffsetParts( parts, indices, vertices, LargestCoordinates( min, max ) );
		return new()
		{
			BoundsMin = min,
			BoundsMax = max,
			Bones = ReadBones( poseCount > 0 ? body[boneStart..] : default, names, parents, skinNames, inverseBinds ),
			SkinBones = skinBones,
			InverseBinds = inverseBinds,
			Parts = parts,
			Collision = collision,
			Materials = ModelData.ReadMaterials( asset.Attributes ),
			Vertices = vertices,
			Indices = indices,
			MorphSize = morphSize
		};
	}

	/// <summary>
	/// The skeleton is stored in the first pose of its animation, which is not always the one the vertices are in. So
	/// bones with vertices are placed by their inverse bind matrices, and only the others by that pose.
	/// </summary>
	static List<SkinnedBone> ReadBones( ReadOnlySpan<byte> poses, string[] names, int[] parents, string[] skinNames, float[] inverseBinds )
	{
		var bones = new List<SkinnedBone>();
		var binds = new Matrix4x4[names.Length];
		var rotations = new Quaternion[names.Length];
		var reader = new AssetReader( poses );
		for ( int i = 0; i < names.Length; i++ )
		{
			int parent = parents[i];
			var local = Matrix4x4.Identity;
			if ( poses.Length > 0 )
			{
				var rotation = Quaternion.Normalize( new( reader.Single(), reader.Single(), reader.Single(), reader.Single() ) );
				// Bones that are hidden by scaling them down sometimes have no valid rotation.
				if ( !float.IsFinite( rotation.LengthSquared() ) ) rotation = Quaternion.Identity;
				var position = new Vector3( reader.Single(), reader.Single(), reader.Single() );
				reader.Skip( 4 );
				var scale = reader.Bytes( 8 );
				local = Matrix4x4.CreateScale( (float)BinaryPrimitives.ReadHalfLittleEndian( scale ), (float)BinaryPrimitives.ReadHalfLittleEndian( scale[2..] ), (float)BinaryPrimitives.ReadHalfLittleEndian( scale[4..] ) )
					* Matrix4x4.CreateFromQuaternion( rotation ) * Matrix4x4.CreateTranslation( position.x, position.y, position.z );
			}
			binds[i] = parent < 0 ? local : local * binds[parent];

			int skin = Array.IndexOf( skinNames, names[i] );
			if ( skin >= 0 )
			{
				var m = inverseBinds.AsSpan( skin * 12, 12 ); // 3x4 with the translation in the last column
				if ( Matrix4x4.Invert( new( m[0], m[4], m[8], 0, m[1], m[5], m[9], 0, m[2], m[6], m[10], 0, m[3], m[7], m[11], 1 ), out var bind ) ) binds[i] = bind;
			}

			// Whole rigs are scaled at times. That is part of the positions here, so the bones have no scale of their own.
			if ( !Matrix4x4.Decompose( binds[i], out var size, out rotations[i], out _ ) ) rotations[i] = parent < 0 ? Quaternion.Identity : rotations[parent];
			var toParent = parent < 0 ? Quaternion.Identity : Quaternion.Inverse( rotations[parent] );
			var offset = binds[i].Translation - (parent < 0 ? default : binds[parent].Translation);
			var relative = Matrix4x4.CreateTranslation( offset ) * Matrix4x4.CreateFromQuaternion( toParent );
			var turn = Quaternion.Normalize( toParent * rotations[i] );
			bones.Add( new( names[i], parent, new Vector3( relative.M41, relative.M42, relative.M43 ), new Vector4( turn.X, turn.Y, turn.Z, turn.W ), (size.X + size.Y + size.Z) / 3 ) );
		}
		// Some rigid models have no skeleton at all.
		if ( bones.Count == 0 ) bones.Add( new( "root", -1, default, new Vector4( 0, 0, 0, 1 ), 1 ) );
		return bones;
	}

	/// <summary>
	/// With morphs, each part's indices start from its own first vertex. The coarser levels start from the lowest vertex that they
	/// still use, which is not stored. It is one of the few that make the indices fit, and the wrong ones stretch the triangles.
	/// </summary>
	static void OffsetParts( List<Part> parts, int[] indices, ReadOnlySpan<byte> vertices, Vector3 scale )
	{
		int start = 0;
		foreach ( var part in parts )
		{
			int end = start;
			for ( int lod = 0; lod < LodCount; lod++ )
			{
				// Levels can share a range, which must only move once.
				bool isRepeat = Array.IndexOf( part.LodStarts, part.LodStarts[lod] ) < lod;
				var level = indices.AsSpan( part.LodStarts[lod], isRepeat ? 0 : part.LodCounts[lod] );
				int highest = start - 1;
				foreach ( ref int index in level )
				{
					index += start;
					highest = Math.Max( highest, index );
				}
				if ( lod == 0 ) end = highest + 1;
				if ( highest >= end ) throw new InvalidDataException( "Part uses more vertices in a coarser level" );
				if ( level.Length == 0 || highest == end - 1 ) continue;

				int best = 0;
				float shortest = float.MaxValue;
				for ( int offset = 0; offset < end - highest; offset++ )
				{
					float length = EdgeLength( level, offset, vertices, scale );
					if ( length < shortest ) (best, shortest) = (offset, length);
				}
				foreach ( ref int index in level ) index += best;
			}
			start = end;
		}
		if ( start * VertexSize != vertices.Length ) throw new InvalidDataException( $"Morphed parts use {start} of {vertices.Length / VertexSize} vertices" );
	}

	/// <summary>The total length of one edge of some hundreds of triangles, if their indices were moved by an offset.</summary>
	static float EdgeLength( ReadOnlySpan<int> indices, int offset, ReadOnlySpan<byte> vertices, Vector3 scale )
	{
		const int samples = 500;
		float total = 0;
		int step = Math.Max( indices.Length / 3 / samples, 1 ) * 3;
		for ( int i = 0; i + 3 <= indices.Length; i += step )
		{
			var a = vertices[((indices[i] + offset) * VertexSize)..];
			var b = vertices[((indices[i + 1] + offset) * VertexSize)..];
			float x = (BinaryPrimitives.ReadInt16LittleEndian( a ) - BinaryPrimitives.ReadInt16LittleEndian( b )) * scale.x;
			float y = (BinaryPrimitives.ReadInt16LittleEndian( a[2..] ) - BinaryPrimitives.ReadInt16LittleEndian( b[2..] )) * scale.y;
			float z = (BinaryPrimitives.ReadInt16LittleEndian( a[4..] ) - BinaryPrimitives.ReadInt16LittleEndian( b[4..] )) * scale.z;
			total += MathF.Sqrt( x * x + y * y + z * z );
		}
		return total;
	}

	/// <summary>Morphs have tables of varying length here, so this looks for the settings that follow them.</summary>
	static void SkipMorphs( ref AssetReader reader )
	{
		int offset = reader.Rest.IndexOf( PhysicsSettings );
		if ( offset < 11 ) throw new InvalidDataException( "Could not find the end of the morphs" );
		reader.Skip( offset );
	}
}

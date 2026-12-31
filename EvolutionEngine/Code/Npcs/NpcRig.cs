using System;
using System.Buffers.Binary;
using EvolutionEngine.Formats;
using Matrix4x4 = System.Numerics.Matrix4x4;
using Quaternion = System.Numerics.Quaternion;
using Float3 = System.Numerics.Vector3;

namespace EvolutionEngine;

/// <summary>A place relative to another, in the game's space and metres.</summary>
internal readonly record struct RigPose( Float3 Position, Quaternion Rotation )
{
	public RigPose In( RigPose parent ) => new( parent.Position + Float3.Transform( Position, parent.Rotation ), Quaternion.Normalize( parent.Rotation * Rotation ) );

	public Matrix4x4 ToMatrix() => Matrix4x4.CreateFromQuaternion( Rotation ) * Matrix4x4.CreateTranslation( Position );
}

/// <param name="Local">Where the bone is in its parent when the model is not animated.</param>
/// <param name="AnimationScale">Turns positions in animations into those of this rig.</param>
internal sealed record RigBone( string Name, int Parent, RigPose Local, float AnimationScale );

internal struct RigVertex
{
	public Float3 Position, Normal, Tangent;
	public float BitangentSign, U, V;
	public byte Bone0, Bone1, Bone2, Bone3;
	public byte Weight0, Weight1, Weight2, Weight3;
}

/// <summary>
/// The body, equipment and weapon of an enemy as one model with one skeleton. The game keeps them apart, but a single model is
/// animated once and cannot come apart. This is in the game's space and does not use the engine, so that it can be tested alone.
/// </summary>
internal sealed class NpcRig
{
	const int MaxBones = 256;
	/// <summary>What the game gives parts that some variants of a model do not show.</summary>
	const string HiddenMaterial = "/EE/Materials/DisableMaterial";

	/// <param name="Material">The path of the material, or null when the model names none.</param>
	public sealed record Part( string Material, NpcPiece Piece, Func<int, (List<RigVertex> Vertices, List<int> Indices)> ReadLod );

	/// <summary>Parents come before their children.</summary>
	public List<RigBone> Bones { get; } = [];
	public List<Part> Parts { get; } = [];
	/// <summary>The bone positions when the model is not animated, in the model's space.</summary>
	public RigPose[] BindPose { get; private set; }
	/// <summary>The end of the weapon furthest from the hand, or the bone itself for weapons that are part of the body.</summary>
	public (int Bone, RigPose Place)? Muzzle { get; private set; }

	/// <summary>The bone of the head, or the highest one there is towards it.</summary>
	public int Head { get; }

	string WeaponBone { get; }
	(Float3 Position, byte Bone)[] _outline;
	readonly float _scale;
	readonly Dictionary<string, int> _slots = new( StringComparer.OrdinalIgnoreCase );

	/// <param name="read">Reads the three files of a model.</param>
	public NpcRig( NpcBlueprint blueprint, Func<string, (byte[] Header, byte[] Body, byte[] Full)> read )
	{
		_scale = blueprint.Scale;
		WeaponBone = blueprint.WeaponPiece?.Bone;
		var skins = new Dictionary<NpcPiece, SkinnedModelData>();
		var statics = new Dictionary<NpcPiece, ModelData>();
		var needed = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		string[] heads = [blueprint.HeadBone, "GAME_C1_HEAD1", "GAME_C1_NECK1", "GAME_C1_SPINE3"];
		needed.UnionWith( heads.Where( x => x is not null ) );
		if ( blueprint.WeaponBone is not null ) needed.Add( blueprint.WeaponBone );
		foreach ( var piece in blueprint.Pieces )
		{
			var (header, body, full) = read( piece.Mesh );
			if ( header.Length == 0 ) throw new InvalidDataException( $"The game has no {piece.Mesh}" );
			var reader = new AssetReader( header );
			if ( AssetHeader.Read( ref reader ).Type == AssetType.SkinnedModel )
			{
				var skin = skins[piece] = SkinnedModelData.Read( header, body, full );
				if ( piece.Bone is null ) needed.UnionWith( skin.Parts.SelectMany( x => x.Bones ).Select( x => skin.Bones[x].Name ) );
			}
			else statics[piece] = ModelData.Read( header, body, full );
			if ( piece.Bone is not null ) needed.Add( piece.Bone );
		}

		// Hair, cloth and faces add bones to those of the body.
		foreach ( var piece in blueprint.Pieces )
			if ( piece.Bone is null && skins.TryGetValue( piece, out var skin ) ) AddBones( skin, needed );
		if ( Bones.Count is 0 or > MaxBones ) throw new InvalidDataException( $"{blueprint.Avatar} has {Bones.Count} bones" );
		// Avatars can inherit the name of a head bone that their own body does not have.
		Head = heads.Select( FindBone ).FirstOrDefault( x => x >= 0 );
		BindPose = ToModelSpace( Bones.Select( x => x.Local ).ToArray() );

		foreach ( var piece in blueprint.Pieces )
		{
			if ( skins.TryGetValue( piece, out var skin ) ) AddSkinned( piece, skin );
			else AddStatic( piece, statics[piece] );
		}
		Parts.RemoveAll( x => x.Material == HiddenMaterial );
		if ( blueprint.WeaponPiece is { } weapon ) Muzzle = FindMuzzle( weapon );
		else if ( FindBone( blueprint.WeaponBone ) is >= 0 and var bone ) Muzzle = (bone, new( default, Quaternion.Identity ));
	}

	public int FindBone( string name ) => name is not null && _slots.TryGetValue( name, out int slot ) ? slot : -1;

	void AddBones( SkinnedModelData skin, HashSet<string> needed )
	{
		var keep = new bool[skin.Bones.Count];
		for ( int i = keep.Length - 1; i >= 0; i-- )
		{
			keep[i] |= i == 0 || needed.Contains( skin.Bones[i].Name );
			if ( keep[i] && skin.Bones[i].Parent >= 0 ) keep[skin.Bones[i].Parent] = true;
		}
		for ( int i = 0; i < keep.Length; i++ )
		{
			var bone = skin.Bones[i];
			if ( !keep[i] || _slots.ContainsKey( bone.Name ) ) continue;
			int parent = bone.Parent < 0 ? (Bones.Count > 0 ? 0 : -1) : _slots[skin.Bones[bone.Parent].Name];
			_slots[bone.Name] = Bones.Count;
			var local = new RigPose( new Float3( bone.Position.x, bone.Position.y, bone.Position.z ) * _scale, new( bone.Rotation.x, bone.Rotation.y, bone.Rotation.z, bone.Rotation.w ) );
			Bones.Add( new( bone.Name, parent, local, _scale * (bone.Parent < 0 ? 1 : skin.Bones[bone.Parent].Scale) ) );
		}
	}

	void AddSkinned( NpcPiece piece, SkinnedModelData skin )
	{
		var own = new RigPose[skin.Bones.Count];
		var slots = new byte[own.Length];
		var toRig = new Matrix4x4[own.Length];
		int fixedTo = piece.Bone is null ? -1 : SlotOf( piece );
		for ( int i = 0; i < own.Length; i++ )
		{
			var bone = skin.Bones[i];
			var local = new RigPose( new( bone.Position.x, bone.Position.y, bone.Position.z ), new( bone.Rotation.x, bone.Rotation.y, bone.Rotation.z, bone.Rotation.w ) );
			own[i] = bone.Parent < 0 ? local : local.In( own[bone.Parent] );
			if ( fixedTo >= 0 )
			{
				(slots[i], toRig[i]) = ((byte)fixedTo, Place( piece, fixedTo ));
				continue;
			}
			// Pieces are not always made in the pose of the body, so vertices are moved from one bone to the other.
			int slot = _slots.GetValueOrDefault( bone.Name );
			slots[i] = (byte)slot;
			Matrix4x4.Invert( own[i].ToMatrix(), out var inverse );
			toRig[i] = inverse * Matrix4x4.CreateScale( _scale ) * BindPose[slot].ToMatrix();
		}

		var scale = ToFloat3( skin.Scale ) / short.MaxValue;
		for ( int i = 0; i < skin.Parts.Count; i++ )
		{
			var part = skin.Parts[i];
			Parts.Add( new( MaterialOf( piece, skin.Materials, i ), piece, lod => Extract( skin.Indices.AsSpan( part.LodStarts[lod], part.LodCounts[lod] ), index =>
			{
				ReadOnlySpan<byte> src = skin.Vertices.AsSpan( index * SkinnedModelData.VertexSize, SkinnedModelData.VertexSize );
				var vertex = ReadVertex( src, scale );
				// The first three weights have 10 bits each, and the last is what remains.
				uint bits = BinaryPrimitives.ReadUInt32LittleEndian( src[28..] );
				Span<int> weights = [(int)(bits & 1023), (int)(bits >> 10 & 1023), (int)(bits >> 20 & 1023), 0];
				weights[3] = Math.Max( 1023 - weights[0] - weights[1] - weights[2], 0 );
				var matrix = default( Matrix4x4 );
				Span<byte> bones = [0, 0, 0, 0];
				for ( int k = 0; k < 4; k++ )
				{
					if ( weights[k] == 0 ) continue; // Unused indices can be out of range.
					int bone = part.Bones[src[24 + k]];
					bones[k] = slots[bone];
					matrix += toRig[bone] * (weights[k] / 1023f);
				}
				Move( ref vertex, matrix );
				(vertex.Bone0, vertex.Bone1, vertex.Bone2, vertex.Bone3) = (bones[0], bones[1], bones[2], bones[3]);
				vertex.Weight1 = ToByte( weights[1] );
				vertex.Weight2 = ToByte( weights[2] );
				vertex.Weight3 = ToByte( weights[3] );
				// The first weight takes the rounding error, so that they add up to one.
				vertex.Weight0 = (byte)Math.Max( 255 - vertex.Weight1 - vertex.Weight2 - vertex.Weight3, 0 );
				return vertex;
			} ) ) );
		}
	}

	void AddStatic( NpcPiece piece, ModelData model )
	{
		int slot = SlotOf( piece );
		var place = Place( piece, slot );
		var scale = ToFloat3( model.Scale ) / short.MaxValue;
		for ( int i = 0; i < model.Parts.Count; i++ )
		{
			var part = model.Parts[i];
			Parts.Add( new( MaterialOf( piece, model.Materials, i ), piece, lod => Extract( model.Indices.AsSpan( part.LodStarts[lod], part.LodCounts[lod] ), index =>
			{
				var vertex = ReadVertex( model.Vertices.AsSpan( index * ModelData.VertexSize, ModelData.VertexSize ), scale );
				Move( ref vertex, place );
				(vertex.Bone0, vertex.Weight0) = ((byte)slot, 255);
				return vertex;
			} ) ) );
		}
	}

	int SlotOf( NpcPiece piece )
	{
		int slot = piece.Bone is null ? 0 : FindBone( piece.Bone );
		return slot >= 0 ? slot : throw new InvalidDataException( $"{piece.Mesh} is attached to {piece.Bone}, which the body does not have" );
	}

	Matrix4x4 Place( NpcPiece piece, int slot )
		=> Matrix4x4.CreateScale( piece.Scale * _scale ) * new RigPose( piece.Position * _scale, piece.Rotation ).ToMatrix() * BindPose[slot].ToMatrix();

	static string MaterialOf( NpcPiece piece, List<string> materials, int part )
	{
		if ( piece.Materials.ElementAtOrDefault( part ) is { } replaced ) return replaced;
		var name = materials.ElementAtOrDefault( part );
		return string.IsNullOrEmpty( name ) ? null : PackagesBin.ResolvePath( PackagesBin.FolderOf( piece.Mesh ), name );
	}

	/// <summary>Copies the vertices that triangles use, in the game's winding.</summary>
	static (List<RigVertex>, List<int>) Extract( ReadOnlySpan<int> source, Func<int, RigVertex> read )
	{
		var vertices = new List<RigVertex>();
		var indices = new List<int>( source.Length );
		var remap = new Dictionary<int, int>();
		foreach ( int index in source )
		{
			if ( !remap.TryGetValue( index, out int target ) )
			{
				remap[index] = target = vertices.Count;
				vertices.Add( read( index ) );
			}
			indices.Add( target );
		}
		return (vertices, indices);
	}

	/// <summary>Both kinds of model start their vertices with the same 24 bytes.</summary>
	static RigVertex ReadVertex( ReadOnlySpan<byte> src, Float3 scale ) => new()
	{
		Position = new Float3( BinaryPrimitives.ReadInt16LittleEndian( src ), BinaryPrimitives.ReadInt16LittleEndian( src[2..] ), BinaryPrimitives.ReadInt16LittleEndian( src[4..] ) ) * scale,
		// Changing handedness flips the bitangent.
		BitangentSign = BinaryPrimitives.ReadInt16LittleEndian( src[6..] ) < 0 ? 1 : -1,
		Normal = ReadDirection( src[8..] ),
		Tangent = ReadDirection( src[12..] ),
		U = (float)BinaryPrimitives.ReadHalfLittleEndian( src[16..] ),
		V = (float)BinaryPrimitives.ReadHalfLittleEndian( src[18..] )
	};

	/// <summary>Reads an octahedral unit vector with 12 bits per coordinate, like ModelLoader does.</summary>
	static Float3 ReadDirection( ReadOnlySpan<byte> src )
	{
		int bits = src[0] << 16 | src[1] << 8 | src[2];
		float x = (bits >> 12) / 4095f * 2 - 1, y = (bits & 0xFFF) / 4095f * 2 - 1;
		float z = 1 - MathF.Abs( x ) - MathF.Abs( y );
		if ( z < 0 ) (x, y) = (MathF.CopySign( 1 - MathF.Abs( y ), x ), MathF.CopySign( 1 - MathF.Abs( x ), y ));
		return Float3.Normalize( new( x, y, z ) );
	}

	static void Move( ref RigVertex vertex, Matrix4x4 matrix )
	{
		vertex.Position = Float3.Transform( vertex.Position, matrix );
		vertex.Normal = Float3.Normalize( Float3.TransformNormal( vertex.Normal, matrix ) );
		vertex.Tangent = Float3.Normalize( Float3.TransformNormal( vertex.Tangent, matrix ) );
	}

	static byte ToByte( int weight ) => (byte)((weight * 255 + 511) / 1023);

	static Float3 ToFloat3( Vector3 v ) => new( v.x, v.y, v.z );

	/// <summary>The weapons' own muzzle positions are in their effects, so this takes the end of the mesh that is furthest from the hand.</summary>
	(int, RigPose)? FindMuzzle( NpcPiece weapon )
	{
		int slot = SlotOf( weapon );
		var points = Parts.Where( x => x.Piece == weapon ).SelectMany( x => x.ReadLod( 0 ).Vertices ).Select( x => x.Position ).ToList();
		if ( points.Count == 0 ) return null;
		Matrix4x4.Invert( BindPose[slot].ToMatrix(), out var toBone );
		var tip = points.MaxBy( x => Float3.DistanceSquared( x, BindPose[slot].Position ) );
		return (slot, new( Float3.Transform( tip, toBone ), Quaternion.Identity ));
	}

	public RigPose[] ToModelSpace( RigPose[] local )
	{
		var result = new RigPose[local.Length];
		for ( int i = 0; i < local.Length; i++ ) result[i] = Bones[i].Parent < 0 ? local[i] : local[i].In( result[Bones[i].Parent] );
		return result;
	}

	/// <summary>The body's vertices by the bone that they follow most, to make hitboxes from. What is worn on the head has a box of its own.</summary>
	/// <param name="weapon">Left out, because it is not part of the body.</param>
	public IEnumerable<(int Bone, bool IsHead, List<Float3> Points)> HitboxPoints( NpcPiece weapon )
	{
		// How far a helmet's middle can be from the bone of the head, in metres.
		const float headSize = 0.3f;
		var points = new List<Float3>[Bones.Count];
		var helmets = new List<(int Bone, bool IsHead, List<Float3> Points)>();
		foreach ( var part in Parts.Where( x => x.Piece != weapon ) )
		{
			var vertices = part.ReadLod( 0 ).Vertices;
			if ( vertices.Count == 0 ) continue;
			// Some helmets are fixed to the chest, which must not make the whole chest count as the head.
			if ( part.Piece.Bone is not null && vertices[0].Bone0 != Head )
			{
				var (min, max) = (vertices.Select( x => x.Position ).Aggregate( Float3.Min ), vertices.Select( x => x.Position ).Aggregate( Float3.Max ));
				if ( Float3.Distance( (min + max) / 2, BindPose[Head].Position ) < headSize * _scale )
				{
					helmets.Add( (vertices[0].Bone0, true, vertices.Select( x => x.Position ).ToList()) );
					continue;
				}
			}
			foreach ( var vertex in vertices )
				if ( vertex.Weight0 > 127 ) (points[vertex.Bone0] ??= []).Add( vertex.Position );
		}

		// The rest of such a helmet is part of the body, at the same height or above.
		foreach ( var (bone, _, helmet) in helmets )
		{
			if ( points[bone] is not { } chest ) continue;
			float bottom = helmet.Min( x => x.Y );
			helmet.AddRange( chest.Where( x => x.Y >= bottom ) );
			chest.RemoveAll( x => x.Y >= bottom );
			if ( chest.Count == 0 ) points[bone] = null;
		}

		// Some bodies have no vertices on the bone of the head, but do on the neck.
		int head = Head;
		while ( head > 0 && points[head] is null && Bones[Bones[head].Parent].Name.Contains( "NECK", StringComparison.OrdinalIgnoreCase ) ) head = Bones[head].Parent;

		// A collar or backpack would stretch the box of the chest over the head. Only for a head on top: a back can be higher than the head of an animal.
		if ( points[head] is { } skull )
		{
			var (bottom, top) = (skull.Min( x => x.Y ), skull.Max( x => x.Y ));
			float limit = bottom + (top - bottom) * 0.25f;
			for ( int i = Bones[head].Parent; i >= 0; i = Bones[i].Parent )
			{
				var (from, to) = (BindPose[i].Position, BindPose[head].Position);
				if ( points[i] is not { } torso || to.Y - from.Y < Float3.Distance( from, to ) * 0.7f ) continue;
				torso.RemoveAll( x => x.Y > limit );
				if ( torso.Count == 0 ) points[i] = null;
			}
		}
		return points.Select( ( x, i ) => (i, IsPartOf( i, head ), x) ).Where( x => x.x is not null ).Concat( helmets );
	}

	/// <summary>Whether a bone is the other or hangs from it, like a jaw from a head.</summary>
	bool IsPartOf( int bone, int other )
	{
		while ( bone > other ) bone = Bones[bone].Parent;
		return bone == other;
	}

	/// <summary>The track in an animation for each bone, or -1.</summary>
	public int[] MatchTracks( AnimationData animation )
		=> Bones.Select( x => Array.FindIndex( animation.TrackNames, y => string.Equals( x.Name, y, StringComparison.OrdinalIgnoreCase ) ) ).Select( x => x >= 0 && animation.Affects( x ) ? x : -1 ).ToArray();

	/// <summary>The pose of an animation, relative to the parents.</summary>
	/// <param name="tracks">From MatchTracks.</param>
	/// <param name="inPlace">Leaves out how the animation moves the character over the ground, because the enemy itself moves.</param>
	/// <param name="keepHeading">Also leaves out how it turns.</param>
	/// <param name="rest">Where bones go that the animation leaves alone. Null for the pose of the model.</param>
	public RigPose[] Sample( AnimationData animation, int[] tracks, int frame, bool inPlace, bool keepHeading, RigPose[] rest = null )
	{
		var pose = new RigPose[Bones.Count];
		for ( int i = 0; i < pose.Length; i++ )
		{
			var bone = Bones[i];
			pose[i] = rest?[i] ?? bone.Local;
			if ( tracks[i] < 0 ) continue;
			pose[i] = Read( tracks[i], frame, bone.AnimationScale );
			if ( i != 0 || !inPlace ) continue;
			var start = Read( tracks[i], 0, bone.AnimationScale );
			pose[i] = new( new( 0, pose[i].Position.Y, 0 ), keepHeading ? start.Rotation : pose[i].Rotation );
		}
		return pose;

		RigPose Read( int track, int at, float scale )
		{
			animation.Sample( track, at, out var position, out var rotation, out _ );
			return new( ToFloat3( position ) * scale, Quaternion.Normalize( new( rotation.x, rotation.y, rotation.z, rotation.w ) ) );
		}
	}

	/// <summary>The space that some poses take up, without the weapon. This uses the coarsest geometry.</summary>
	/// <param name="poses">In the model's space.</param>
	public (Float3 Min, Float3 Max) Measure( IEnumerable<RigPose[]> poses )
	{
		_outline ??= Parts.Where( x => x.Piece.Bone is null || x.Piece.Bone != WeaponBone ).SelectMany( x => x.ReadLod( ModelData.LodCount - 1 ).Vertices )
			.Select( x => (x.Position, x.Bone0) ).ToArray();
		var (min, max) = (new Float3( float.MaxValue ), new Float3( float.MinValue ));
		foreach ( var pose in poses )
		{
			var move = new Matrix4x4[pose.Length];
			for ( int i = 0; i < move.Length; i++ )
			{
				Matrix4x4.Invert( BindPose[i].ToMatrix(), out var inverse );
				move[i] = inverse * pose[i].ToMatrix();
			}
			foreach ( var (position, bone) in _outline )
			{
				var moved = Float3.Transform( position, move[bone] );
				(min, max) = (Float3.Min( min, moved ), Float3.Max( max, moved ));
			}
		}
		return (min, max);
	}
}

namespace DungeonKeeper2;

enum KmfType
{
	Mesh = 1,
	Animation = 2,
	Group = 3
}

[Flags]
enum KmfMaterialFlags
{
	None = 0,

	/// <summary>The texture's alpha cuts holes in the surface.</summary>
	HasAlpha = 0x1,
	DoubleSided = 0x2,
	Additive = 0x4,

	/// <summary>Only ice uses this, with a texture that is named translucent.</summary>
	Translucent = 0x8,
	Shiny = 0x40,

	/// <summary>Lava, gems and other surfaces that are not shaded.</summary>
	Bright = 0x80,
	Invisible = 0x100
}

sealed class KmfMaterial
{
	public string Name;

	/// <summary>One texture, or the frames or variations of the surface.</summary>
	public string[] Textures;
	public KmfMaterialFlags Flags;
}

struct KmfVertex
{
	/// <summary>Which position the vertex takes, shared by the vertices along a seam.</summary>
	public ushort Position;
	public Vector2 TexCoord;
	public Vector3 Normal;
}

/// <summary>The faces of a model that share a material.</summary>
sealed class KmfSprite
{
	public int Material;
	public KmfVertex[] Vertices;

	/// <summary>Three vertices per triangle, clockwise. Only the most detailed of the stored levels.</summary>
	public byte[] Triangles;
}

readonly record struct KmfGroupElement( string Name, Vector3 Position );

/// <summary>
/// A model from Meshes.WAD. It is a static mesh, a mesh whose vertices are animated, or a group that
/// places other models. Positions are in the game's own space: a unit is a map tile, y is forward and
/// z points down.
/// </summary>
sealed class KmfFile
{
	const int Version = 17;
	const int FramesPerIndexChunk = 128;

	public KmfType Type { get; private set; }
	public string Name { get; private set; }
	public KmfMaterial[] Materials { get; private set; } = [];
	public KmfSprite[] Sprites { get; private set; } = [];
	public KmfGroupElement[] Elements { get; private set; } = [];

	/// <summary>How many positions there are for vertices to take.</summary>
	public int PositionCount { get; private set; }

	/// <summary>One for a static mesh.</summary>
	public int FrameCount { get; private set; } = 1;

	/// <summary>An animation that plays on from its last frame to its first.</summary>
	public bool Loops { get; private set; }

	Vector3[] _positions;

	// An animated position is a run of keys, each a packed position and the frame it is reached on.
	// For every block of frames the index table says where a position's keys begin, and the frame
	// offsets say how far along that run each frame is.
	int[] _keyStarts;
	byte[] _keyOffsets;
	uint[] _keyPositions;
	byte[] _keyFrames;
	float _scale;

	public static KmfFile Read( byte[] data )
	{
		var reader = new ByteReader( data );
		var file = new KmfFile();

		Expect( reader, "KMSH" );
		int version = reader.ReadInt32();
		if ( version != Version )
			throw new InvalidDataException( $"Unsupported KMF version {version}" );

		Expect( reader, "HEAD" );
		file.Type = (KmfType)reader.ReadInt32();
		reader.ReadInt32();

		if ( file.Type != KmfType.Group )
			file.ReadMaterials( reader );

		switch ( file.Type )
		{
			case KmfType.Mesh: file.ReadMesh( reader ); break;
			case KmfType.Animation: file.ReadAnimation( reader ); break;
			case KmfType.Group: file.ReadGroup( reader ); break;
			default: throw new InvalidDataException( $"Unknown KMF type {(int)file.Type}" );
		}

		return file;
	}

	/// <summary>Every chunk starts with a tag and its size, the eight bytes of those included.</summary>
	static int Expect( ByteReader reader, string tag )
	{
		var found = reader.ReadFixedString( 4 );
		if ( found != tag )
			throw new InvalidDataException( $"Expected KMF chunk '{tag}', found '{found}'" );

		return reader.ReadInt32();
	}

	void ReadMaterials( ByteReader reader )
	{
		Expect( reader, "MATL" );
		Materials = new KmfMaterial[reader.ReadInt32()];

		for ( int i = 0; i < Materials.Length; i++ )
		{
			int end = reader.Position;
			end += Expect( reader, "MAT2" );

			var material = new KmfMaterial { Name = reader.ReadCString() };
			material.Textures = new string[reader.ReadInt32()];
			for ( int t = 0; t < material.Textures.Length; t++ )
				material.Textures[t] = reader.ReadCString();

			material.Flags = (KmfMaterialFlags)reader.ReadInt32();

			// Brightness, gamma and the name of an environment map follow
			reader.Position = end;
			Materials[i] = material;
		}
	}

	void ReadMesh( ByteReader reader )
	{
		Expect( reader, "MESH" );
		Expect( reader, "HEAD" );
		Name = reader.ReadCString();
		int spriteCount = reader.ReadInt32();
		PositionCount = reader.ReadInt32();
		reader.ReadVector3(); // centre of the bounds
		reader.ReadSingle(); // radius of the bounds
		int lodCount = reader.ReadInt32();

		SkipChunk( reader, "CTRL" );
		ReadSprites( reader, spriteCount, lodCount, animated: false );

		Expect( reader, "GEOM" );
		_positions = new Vector3[PositionCount];
		for ( int i = 0; i < PositionCount; i++ )
			_positions[i] = reader.ReadVector3();
	}

	void ReadAnimation( ByteReader reader )
	{
		Expect( reader, "ANIM" );
		Expect( reader, "HEAD" );
		Name = reader.ReadCString();
		int spriteCount = reader.ReadInt32();
		FrameCount = reader.ReadInt32();
		PositionCount = reader.ReadInt32();
		int keyCount = reader.ReadInt32();
		Loops = reader.ReadInt32() == 1;
		reader.ReadVector3(); // centre of the bounds
		reader.ReadSingle(); // radius of the bounds
		_scale = reader.ReadSingle();
		int lodCount = reader.ReadInt32();

		if ( FrameCount <= 0 )
			throw new InvalidDataException( "KMF animation has no frames" );

		SkipChunk( reader, "CTRL" );
		ReadSprites( reader, spriteCount, lodCount, animated: true );

		Expect( reader, "ITAB" );
		_keyStarts = new int[((FrameCount - 1) / FramesPerIndexChunk + 1) * PositionCount];
		for ( int i = 0; i < _keyStarts.Length; i++ )
			_keyStarts[i] = reader.ReadInt32();

		Expect( reader, "GEOM" );
		_keyPositions = new uint[keyCount];
		_keyFrames = new byte[keyCount];
		for ( int i = 0; i < keyCount; i++ )
		{
			_keyPositions[i] = reader.ReadUInt32();
			_keyFrames[i] = reader.ReadByte();
		}

		Expect( reader, "VGEO" );
		_keyOffsets = reader.ReadBytes( PositionCount * FrameCount );
	}

	void ReadGroup( ByteReader reader )
	{
		Expect( reader, "GROP" );
		Expect( reader, "HEAD" );
		Elements = new KmfGroupElement[reader.ReadInt32()];

		for ( int i = 0; i < Elements.Length; i++ )
		{
			Expect( reader, "ELEM" );
			Elements[i] = new KmfGroupElement( reader.ReadCString(), reader.ReadVector3() );
		}
	}

	static void SkipChunk( ByteReader reader, string tag )
	{
		int start = reader.Position;
		reader.Position = start + Expect( reader, tag );
	}

	void ReadSprites( ByteReader reader, int spriteCount, int lodCount, bool animated )
	{
		Expect( reader, "SPRS" );

		Sprites = new KmfSprite[spriteCount];
		var triangleCounts = new int[spriteCount][];

		for ( int i = 0; i < spriteCount; i++ )
		{
			Expect( reader, "SPHD" );

			triangleCounts[i] = new int[lodCount];
			for ( int lod = 0; lod < lodCount; lod++ )
				triangleCounts[i][lod] = reader.ReadInt32();

			Sprites[i] = new KmfSprite { Vertices = new KmfVertex[reader.ReadInt32()] };
			reader.ReadSingle();
		}

		for ( int i = 0; i < spriteCount; i++ )
		{
			var sprite = Sprites[i];

			Expect( reader, "SPRS" );
			sprite.Material = reader.ReadInt32();

			// Animated models wrap their triangles and vertices in chunks, static ones store them bare
			if ( animated ) Expect( reader, "POLY" );

			sprite.Triangles = lodCount > 0 ? reader.ReadBytes( triangleCounts[i][0] * 3 ) : [];
			for ( int lod = 1; lod < lodCount; lod++ )
				reader.Position += triangleCounts[i][lod] * 3;

			if ( animated ) Expect( reader, "VERT" );

			for ( int v = 0; v < sprite.Vertices.Length; v++ )
			{
				ref var vertex = ref sprite.Vertices[v];

				// The two kinds of model order the same fields differently
				if ( !animated ) vertex.Position = reader.ReadUInt16();
				vertex.TexCoord = new Vector2( reader.ReadUInt16(), reader.ReadUInt16() ) / 32768f;
				vertex.Normal = reader.ReadVector3();
				if ( animated ) vertex.Position = reader.ReadUInt16();

				if ( vertex.Position >= PositionCount )
					throw new InvalidDataException( "KMF vertex refers to a missing position" );
			}

			foreach ( var index in sprite.Triangles )
			{
				if ( index >= sprite.Vertices.Length )
					throw new InvalidDataException( "KMF triangle refers to a missing vertex" );
			}
		}
	}

	/// <summary>Where a position is on a frame, in the game's space.</summary>
	public Vector3 GetPosition( int position, int frame )
	{
		if ( _positions is not null )
			return _positions[position];

		frame = Math.Clamp( frame, 0, FrameCount - 1 );

		int frameInChunk = frame % FramesPerIndexChunk;
		int key = _keyStarts[frame / FramesPerIndexChunk * PositionCount + position] + _keyOffsets[position * FrameCount + frame];
		var from = Unpack( _keyPositions[key] );

		// The key after belongs to this position while its frame is later, then the run has ended
		if ( key + 1 >= _keyPositions.Length || _keyFrames[key + 1] <= _keyFrames[key] )
			return from;

		float fraction = (frameInChunk - _keyFrames[key]) / (float)(_keyFrames[key + 1] - _keyFrames[key]);
		return Vector3.Lerp( from, Unpack( _keyPositions[key + 1] ), Math.Clamp( fraction, 0f, 1f ) );
	}

	/// <summary>Three ten bit coordinates, each a fraction of the animation's scale.</summary>
	Vector3 Unpack( uint packed )
	{
		float x = (int)((packed >> 20) & 0x3FF) - 0x200;
		float y = (int)((packed >> 10) & 0x3FF) - 0x200;
		float z = (int)(packed & 0x3FF) - 0x200;
		return new Vector3( x, y, z ) * (_scale / 511f);
	}
}

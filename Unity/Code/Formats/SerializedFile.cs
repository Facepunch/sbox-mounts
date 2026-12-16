using System.Buffers.Binary;
using System.Text;

namespace Unity;

internal enum ClassId
{
	GameObject = 1,
	Transform = 4,
	Camera = 20,
	Material = 21,
	MeshRenderer = 23,
	Texture2D = 28,
	MeshFilter = 33,
	Mesh = 43,
	Rigidbody = 54,
	MeshCollider = 64,
	BoxCollider = 65,
	AnimationClip = 74,
	TagManager = 78,
	AudioSource = 82,
	AudioClip = 83,
	Cubemap = 89,
	Avatar = 90,
	AnimatorController = 91,
	ScriptMapper = 94,
	Animator = 95,
	RenderSettings = 104,
	Light = 108,
	MonoBehaviour = 114,
	SphereCollider = 135,
	CapsuleCollider = 136,
	SkinnedMeshRenderer = 137,
	BuildSettings = 141,
	ConfigurableJoint = 153,
	LODGroup = 205,
	ReflectionProbe = 215,
	RectTransform = 224
}

/// <summary>An object in one of the game's serialized files. Null references have no file.</summary>
internal readonly record struct ObjectRef( SerializedFile File, long Id )
{
	public bool IsNull => File is null;
	public ClassId Class => File is not null && File.Objects.TryGetValue( Id, out var info ) ? info.Class : default;

	public ObjectReader Open() => File.Open( Id );

	/// <summary>Most assets start with their name.</summary>
	public string Name => Open().String();
}

/// <summary>
/// A Unity asset or level file: a table of typed objects that reference each other, and objects in other files, by id.
/// </summary>
internal sealed class SerializedFile : IDisposable
{
	internal readonly record struct ObjectInfo( long Offset, int Size, ClassId Class );

	const int FormatVersion = 22;

	public string Name { get; }
	public string UnityVersion { get; }
	public Dictionary<long, ObjectInfo> Objects { get; }

	readonly UnityData game;
	readonly Stream stream;
	readonly string[] externals;
	byte[] contents;

	public SerializedFile( UnityData game, string name, Stream stream )
	{
		this.game = game;
		this.stream = stream;
		Name = name;

		var header = new byte[48];
		stream.ReadExactly( header );
		int version = BinaryPrimitives.ReadInt32BigEndian( header.AsSpan( 8 ) );
		if ( version != FormatVersion || header[16] != 0 )
			throw new NotSupportedException( $"{name} uses Unity serialized file version {version}, only {FormatVersion} is supported." );
		int metadataSize = checked((int)BinaryPrimitives.ReadUInt32BigEndian( header.AsSpan( 20 ) ));
		long dataOffset = BinaryPrimitives.ReadInt64BigEndian( header.AsSpan( 32 ) );

		var metadata = new byte[metadataSize];
		stream.ReadExactly( metadata );
		int position = 0;

		int Int32()
		{
			position += 4;
			return BinaryPrimitives.ReadInt32LittleEndian( metadata.AsSpan( position - 4 ) );
		}
		long Int64()
		{
			position += 8;
			return BinaryPrimitives.ReadInt64LittleEndian( metadata.AsSpan( position - 8 ) );
		}
		string CString()
		{
			int start = position;
			position = Array.IndexOf( metadata, (byte)0, start ) + 1;
			if ( position == 0 ) throw new InvalidDataException( $"{name} has an unterminated string." );
			return Encoding.UTF8.GetString( metadata, start, position - start - 1 );
		}

		UnityVersion = CString();
		position += 4; // platform
		bool hasTypeTrees = metadata[position++] != 0;
		var classes = new ClassId[Int32()];
		for ( int i = 0; i < classes.Length; i++ )
		{
			classes[i] = (ClassId)Int32();
			position += 3; // stripped flag, script index
			if ( classes[i] == ClassId.MonoBehaviour ) position += 16;
			position += 16;
			if ( !hasTypeTrees ) continue;
			int nodes = Int32(), strings = Int32();
			position += nodes * 32 + strings;
			position += Int32() * 4;
		}

		int count = Int32();
		Objects = new( count );
		for ( int i = 0; i < count; i++ )
		{
			position = (position + 3) & ~3;
			long id = Int64(), offset = Int64();
			int size = Int32();
			Objects[id] = new( dataOffset + offset, size, classes[Int32()] );
		}

		int scripts = Int32();
		for ( int i = 0; i < scripts; i++ )
		{
			position += 4;
			position = ((position + 3) & ~3) + 8;
		}

		externals = new string[Int32()];
		for ( int i = 0; i < externals.Length; i++ )
		{
			CString();
			position += 20; // guid, type
			externals[i] = CString();
		}
	}

	public IEnumerable<ObjectRef> All( ClassId type )
	{
		foreach ( var (id, info) in Objects )
			if ( info.Class == type ) yield return new( this, id );
	}

	/// <summary>Follows a reference. File 0 is this file, others count from the external list.</summary>
	public ObjectRef Resolve( int file, long id )
	{
		if ( id == 0 ) return default;
		var target = file == 0 ? this : (uint)(file - 1) < (uint)externals.Length ? game.File( externals[file - 1] ) : null;
		return target is not null && target.Objects.ContainsKey( id ) ? new( target, id ) : default;
	}

	public ObjectReader Open( long id )
	{
		if ( !Objects.TryGetValue( id, out var info ) )
			throw new InvalidDataException( $"{Name} has no object {id}." );
		return contents is { } all
			? new( this, all, checked((int)info.Offset), info.Size )
			: new( this, Read( info.Offset, info.Size ), 0, info.Size );
	}

	/// <summary>
	/// Keep the whole file in memory until disposed. Walking every object is far quicker from memory than with a disk read each.
	/// </summary>
	public IDisposable Preload()
	{
		contents = Read( 0, checked((int)stream.Length) );
		return new Preloaded( this );
	}

	sealed class Preloaded( SerializedFile file ) : IDisposable
	{
		public void Dispose() => file.contents = null;
	}

	byte[] Read( long offset, int size )
	{
		var bytes = new byte[size];
		lock ( stream )
		{
			stream.Position = offset;
			stream.ReadExactly( bytes );
		}
		return bytes;
	}

	public void Dispose() => stream.Dispose();
}

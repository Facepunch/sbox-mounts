using System.Buffers.Binary;
using System.Text;

namespace Unity;

/// <summary>Prefer the fields shipped in a bundle. Player builds can strip the trees, leaving just the editor version.</summary>
internal sealed class Layout
{
	readonly int major;
	readonly int minor;
	readonly Dictionary<ClassId, HashSet<string>> fields = [];
	public TypeTreeNode ShaderTree { get; private set; }
	static readonly Dictionary<int, string> CommonStrings = new()
	{
		[49] = "Array",
		[106] = "data",
		[155] = "first",
		[222] = "int",
		[387] = "m_Index",
		[427] = "m_Name",
		[519] = "m_Type",
		[543] = "pair",
		[778] = "second",
		[795] = "size",
		[814] = "SInt64",
		[821] = "SInt8",
		[840] = "string",
		[907] = "UInt16",
		[914] = "UInt32",
		[928] = "UInt8",
		[934] = "unsigned int",
		[981] = "vector"
	};

	public Layout( string version )
	{
		var parts = version.Split( '.' );
		if ( parts.Length < 2 || !int.TryParse( parts[0], out major ) || !int.TryParse( parts[1], out minor ) )
			throw new InvalidDataException( $"Invalid Unity version '{version}'." );
	}

	public void ReadTree( ClassId type, ObjectReader reader )
	{
		int count = reader.Count( 32 );
		int length = reader.Int32();
		var nodes = reader.Take( count * 32 );
		var strings = reader.Take( length );
		if ( type is not (ClassId.Texture2D or ClassId.Cubemap or ClassId.Mesh or ClassId.MeshRenderer
			or ClassId.SkinnedMeshRenderer or ClassId.Rigidbody or ClassId.Shader) && !ColliderData.Is( type ) ) return;

		// Format 22 nodes are 32 bytes. Keep the shader tree so a mount can locate its
		// client-installed compressed platform programs without embedding extracted code.
		var names = fields[type] = [];
		TypeTreeNode root = null;
		var parents = new List<TypeTreeNode>();
		for ( int i = 0; i < count; i++ )
		{
			var node = nodes[(i * 32)..];
			int depth = node[2];
			int typeOffset = BinaryPrimitives.ReadInt32LittleEndian( node[4..] );
			int nameOffset = BinaryPrimitives.ReadInt32LittleEndian( node[8..] );
			int size = BinaryPrimitives.ReadInt32LittleEndian( node[12..] );
			uint flags = BinaryPrimitives.ReadUInt32LittleEndian( node[20..] );
			var name = LocalString( strings, nameOffset );

			if ( depth == 1 && name is not null )
				names.Add( name );

			if ( type != ClassId.Shader ) continue;

			var treeNode = new TypeTreeNode( typeOffset, nameOffset, name, size, flags );
			if ( depth == 0 )
			{
				root = treeNode;
				parents.Clear();
				parents.Add( treeNode );
				continue;
			}

			while ( parents.Count > depth ) parents.RemoveAt( parents.Count - 1 );
			if ( parents.Count != depth )
				throw new InvalidDataException( "Invalid Unity shader type-tree depth." );

			parents[^1].Children.Add( treeNode );
			parents.Add( treeNode );
		}

		if ( type == ClassId.Shader )
			ShaderTree = root ?? throw new InvalidDataException( "Unity shader type tree has no root." );
	}

	static string LocalString( ReadOnlySpan<byte> strings, int offset )
	{
		// Negative offsets refer to Unity's shared type-tree string table. Keep the
		// small subset needed to walk Shader parsed-form reflection maps.
		if ( offset < 0 ) return CommonStrings.GetValueOrDefault( offset & int.MaxValue );
		if ( offset >= strings.Length ) return null;
		int end = strings[offset..].IndexOf( (byte)0 );
		if ( end < 0 ) throw new InvalidDataException( "Invalid Unity type tree string." );
		return Encoding.UTF8.GetString( strings.Slice( offset, end ) );
	}

	bool AtLeast( int year, int update = 0 ) => major > year || major == year && minor >= update;

	bool Has( ClassId type, string field, bool fallback ) =>
		fields.TryGetValue( type, out var names ) ? names.Contains( field ) : fallback;

	public int TextureFlags( ClassId type ) => Has( type, "m_DownscaleFallback", !AtLeast( 6000, 3 ) ) ? 8 : 4;
	public bool HasMipGroup( ClassId type ) => Has( type, "m_MipmapLimitGroupName", AtLeast( 2022, 2 ) );
	public bool HasCookingOptions => Has( ClassId.Mesh, "m_CookingOptions", AtLeast( 2022, 1 ) );
	public bool HasLayerOverrides( ClassId type ) => Has( type, "m_IncludeLayers", AtLeast( 2022, 2 ) );
	public bool HasMaskInteraction => Has( ClassId.SkinnedMeshRenderer, "m_MaskInteraction", AtLeast( 6000 ) );
	public int RendererFlags( ClassId type )
	{
		if ( Has( type, "m_ForceMeshLod", AtLeast( 6000, 2 ) ) ) return 24;
		return Has( type, "m_SmallMeshCulling", AtLeast( 6000 ) ) ? 16 : 12;
	}
}

/// <summary>One field in a serialized Unity type tree.</summary>
internal sealed class TypeTreeNode
{
	const int CommonOffsetMask = int.MaxValue;
	const int CommonArray = 49;
	const int CommonString = 840;

	public TypeTreeNode( int typeOffset, int nameOffset, string name, int size, uint flags )
	{
		TypeOffset = typeOffset;
		NameOffset = nameOffset;
		Name = name;
		Size = size;
		Flags = flags;
	}

	public int TypeOffset { get; }
	public int NameOffset { get; }
	public string Name { get; }
	public int Size { get; }
	public uint Flags { get; }
	public List<TypeTreeNode> Children { get; } = [];
	public bool IsArray => TypeOffset < 0 && (TypeOffset & CommonOffsetMask) == CommonArray;
	public bool IsString => TypeOffset < 0 && (TypeOffset & CommonOffsetMask) == CommonString;
	public bool Align => (Flags & 0x4000) != 0;
}

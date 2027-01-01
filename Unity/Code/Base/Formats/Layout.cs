using System.Buffers.Binary;
using System.Text;

namespace Unity;

/// <summary>Prefer the fields shipped in a bundle. Player builds can strip the trees, leaving just the editor version.</summary>
internal sealed class Layout
{
	readonly int major;
	readonly int minor;
	readonly Dictionary<ClassId, HashSet<string>> fields = [];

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
			or ClassId.SkinnedMeshRenderer or ClassId.Rigidbody) && !ColliderData.Is( type ) ) return;

		// Format 22 nodes are 32 bytes. Only top-level, type-specific names are needed here.
		var names = fields[type] = [];
		for ( int i = 0; i < count; i++ )
		{
			var node = nodes[(i * 32)..];
			if ( node[2] != 1 ) continue;
			int offset = BinaryPrimitives.ReadInt32LittleEndian( node[8..] );
			if ( offset < 0 ) continue; // Unity's common string table
			int end = offset < strings.Length ? strings[offset..].IndexOf( (byte)0 ) : -1;
			if ( end < 0 ) throw new InvalidDataException( "Invalid Unity type tree string." );
			names.Add( Encoding.UTF8.GetString( strings.Slice( offset, end ) ) );
		}
	}

	bool AtLeast( int year, int update = 0 ) => major > year || major == year && minor >= update;

	bool Has( ClassId type, string field, bool fallback ) =>
		fields.TryGetValue( type, out var names ) ? names.Contains( field ) : fallback;

	public int TextureFlags( ClassId type ) => Has( type, "m_DownscaleFallback", !AtLeast( 6000, 3 ) ) ? 8 : 4;
	public bool HasMipGroup( ClassId type ) => Has( type, "m_MipmapLimitGroupName", AtLeast( 2022, 2 ) );
	public bool HasCookingOptions => Has( ClassId.Mesh, "m_CookingOptions", AtLeast( 2022, 1 ) );
	public bool HasLayerOverrides( ClassId type ) => Has( type, "m_IncludeLayers", AtLeast( 2022, 2 ) );
	public bool HasMaskInteraction => Has( ClassId.SkinnedMeshRenderer, "m_MaskInteraction", AtLeast( 6000 ) );
	// Unity 6 also changed classes whose trees aren't kept, so only the version tells for these.
	public bool HasLightShape => !AtLeast( 6000 );
	/// <summary>Unity 6.4 moved the high definition point and spot lights' radius onto the light.</summary>
	public bool HasLightShapeRadius => Has( ClassId.Light, "m_ShapeRadius", AtLeast( 6000, 4 ) );
	/// <summary>Particle systems are read as Unity 6 lays them out, the only layout checked against a game.</summary>
	public bool HasParticleLayout => AtLeast( 6000 );
	public int LightCookieSize => AtLeast( 6000, 3 ) ? 8 : 4;
	public bool HasAudioResource => AtLeast( 6000 );
	public bool HasTransitionsOnStart => AtLeast( 6000 );
	public bool HasControllerEntityIds => AtLeast( 6000 );
	/// <summary>Whether a particle renderer has trails' custom vertex streams after its own.</summary>
	public bool HasTrailVertexStreams => AtLeast( 2023, 2 );
	/// <summary>Whether high definition light data has a spot's inner cone, as a percentage, as its eighth field. Known in Unity 6.0 and 6.4.</summary>
	public bool HasSpotPercent => AtLeast( 6000 );
	/// <summary>Where a high definition light's dimmer and the fields after it sit, or null where unknown. Checked in 6.4.</summary>
	public int? LightDimmerOffset => AtLeast( 6000, 4 ) ? 72 : null;
	/// <summary>Where a high definition light's IES profile sits, or null where unknown. Checked in 6.4; 6.0's couldn't be.</summary>
	public int? IesSpotOffset => AtLeast( 6000, 4 ) ? 148 : null;
	/// <summary>
	/// Where a high definition probe's settings start, or null where unknown. 6.4 puts the fields it migrates from first.
	/// 6.0's and 6.4's are known, and 6.1 to 6.3 are taken to be 6.0's.
	/// </summary>
	public int? ProbeSettingsOffset => !AtLeast( 6000 ) ? null : AtLeast( 6000, 4 ) ? 488 : 0;
	public int RendererFlags( ClassId type )
	{
		if ( Has( type, "m_ForceMeshLod", AtLeast( 6000, 2 ) ) ) return 24;
		return Has( type, "m_SmallMeshCulling", AtLeast( 6000 ) ) ? 16 : 12;
	}
}

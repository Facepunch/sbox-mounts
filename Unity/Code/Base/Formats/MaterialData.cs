namespace Unity;

internal sealed class MaterialData
{
	public readonly record struct TextureSlot( ObjectRef Texture, Vector2 Scale, Vector2 Offset );

	public ObjectRef Shader { get; }
	public HashSet<string> Keywords { get; }
	public int RenderQueue { get; }
	public Dictionary<string, TextureSlot> Textures { get; } = [];
	public Dictionary<string, float> Floats { get; } = [];
	public Dictionary<string, Color> Colors { get; } = [];

	public MaterialData( ObjectReader reader )
	{
		reader.SkipBytes(); // name
		Shader = reader.Reference();
		Keywords = [.. reader.Array( reader.String )];
		reader.SkipStrings(); // keywords the shader doesn't have
		reader.Skip( 8 ); // lightmap flags, instancing, double sided lighting
		RenderQueue = reader.Int32();
		for ( int i = reader.Count(); i > 0; i-- )
		{
			reader.SkipBytes();
			reader.SkipBytes();
		}
		reader.SkipStrings(); // disabled passes
		for ( int i = reader.Count(); i > 0; i-- )
			Textures[reader.String()] = new( reader.Reference(), reader.Vector2(), reader.Vector2() );
		for ( int i = reader.Count(); i > 0; i-- )
			Floats[reader.String()] = reader.Int32();
		for ( int i = reader.Count(); i > 0; i-- )
			Floats[reader.String()] = reader.Single();
		for ( int i = reader.Count(); i > 0; i-- )
			Colors[reader.String()] = reader.Color();

		// A material keeps the values of shaders it used to have. Only the ones its shader has count.
		// The same name can be a texture to the shader and a leftover colour, so the kind has to agree too.
		if ( Declared( Shader ) is { } declared )
		{
			bool Has( string key, params Kind[] kinds ) => declared.TryGetValue( key, out var kind ) && kinds.Contains( kind );
			foreach ( var key in Textures.Keys.Where( k => !Has( k, Kind.Texture ) ).ToList() ) Textures.Remove( key );
			foreach ( var key in Floats.Keys.Where( k => !Has( k, Kind.Float, Kind.Range, Kind.Int ) ).ToList() ) Floats.Remove( key );
			foreach ( var key in Colors.Keys.Where( k => !Has( k, Kind.Color, Kind.Vector ) ).ToList() ) Colors.Remove( key );
		}
	}

	internal enum Kind { Color, Vector, Float, Range, Texture, Int }

	static readonly Dictionary<ObjectRef, Dictionary<string, Kind>> declarations = [];

	/// <summary>Lets go of the shaders read so far, and the files they're in.</summary>
	internal static void ForgetShaders()
	{
		lock ( declarations ) declarations.Clear();
	}

	/// <summary>The properties a shader has and their kinds, from its parsed form. Null where that can't be read, as in older versions.</summary>
	internal static Dictionary<string, Kind> Declared( ObjectRef shader )
	{
		if ( shader.IsNull ) return null;
		lock ( declarations )
			if ( declarations.TryGetValue( shader, out var known ) ) return known;
		Dictionary<string, Kind> names = null;
		try
		{
			var reader = shader.Open();
			reader.SkipBytes(); // name
			int count = reader.Count();
			if ( count is > 0 and < 4096 )
			{
				names = [];
				for ( int i = 0; i < count; i++ )
				{
					var name = reader.String();
					reader.SkipBytes(); // description
					reader.SkipStrings(); // attributes
					var kind = (Kind)reader.Int32();
					reader.Skip( 4 + 16 ); // flags, default value
					reader.SkipBytes(); // default texture
					reader.Skip( 4 ); // its dimension
					if ( name.Length == 0 || !name.All( c => char.IsAsciiLetterOrDigit( c ) || c == '_' ) || kind > Kind.Int ) { names = null; break; }
					names[name] = kind;
				}
			}
		}
		catch ( Exception ) { names = null; }
		lock ( declarations ) declarations[shader] = names;
		return names;
	}

	public float Float( string name, float fallback = 0 ) => Floats.GetValueOrDefault( name, fallback );
	public Color Color( string name, Color fallback ) => Colors.GetValueOrDefault( name, fallback );
	public ObjectRef Texture( string name ) => Textures.GetValueOrDefault( name ).Texture;

	/// <summary>A high definition decal's material, which a projector or a mesh draws over what's under it.</summary>
	public bool IsDecal => Floats.ContainsKey( "_DecalMeshBiasType" );

	public enum Role { Color, Normal, Mask }

	/// <summary>The slots of the shaders that come with Unity, which hold what their names say.</summary>
	static readonly HashSet<string> Standard = ["_BaseColorMap", "_UnlitColorMap", "_BaseMap", "_MainTex", "_NormalMap", "_BumpMap", "_MaskMap",
		"_EmissiveColorMap", "_EmissionMap", "_DetailMap", "_DetailAlbedoMap", "_DetailNormalMap", "_DetailMask", "_HeightMap", "_ParallaxMap",
		"_OcclusionMap", "_MetallicGlossMap", "_SpecGlossMap", "_SpecularColorMap", "_ThicknessMap", "_CoatMaskMap", "_SubsurfaceMaskMap",
		"_TransmissionMaskMap", "_IridescenceMaskMap", "_IridescenceThicknessMap", "_AnisotropyMap", "_TangentMap", "_BentNormalMap",
		"_TangentMapOS", "_NormalMapOS", "_BentNormalMapOS", "_DistortionVectorMap", "_TransmittanceColorMap"];

	/// <summary>
	/// The slot holding a texture with a role: by name in Unity's shaders, else by the texture's own name, as Shader Graph
	/// names its slots after nodes.
	/// </summary>
	public string Slot( Role role )
	{
		string[] named = role switch
		{
			Role.Color => ["_BaseColorMap", "_UnlitColorMap", "_BaseMap", "_MainTex"],
			Role.Normal => ["_NormalMap", "_BumpMap"],
			_ => ["_MaskMap"]
		};
		if ( named.FirstOrDefault( s => !Texture( s ).IsNull ) is { } slot ) return slot;

		// The last word says what it is (Wall_Normals_Basemap is a colour), and failing that, any word does.
		static string LastKind( string name )
		{
			var words = name.Split( ['_', ' ', '-'], StringSplitOptions.RemoveEmptyEntries );
			return words.Length > 0 ? Word( words[^1] ) : "";
		}
		static string Word( string word ) =>
			Is( word, "normal", "normals", "nmp", "nrm", "n", "bump" ) ? "normal"
			: Is( word, "mask", "maskmap", "metallic", "ms" ) ? "mask"
			: Is( word, "albedo", "abedo", "basecolor", "basemap", "diffuse", "color", "colour", "tga", "d", "albedotransparency", "maintex", "basecolormap" ) ? "color"
			: "";
		static bool Is( string word, params string[] words ) => words.Any( w => word.Equals( w, StringComparison.OrdinalIgnoreCase ) );
		static string Kind( string name )
		{
			if ( LastKind( name ) is { Length: > 0 } last ) return last;
			bool Has( params string[] parts ) => parts.Any( w => name.Contains( w, StringComparison.OrdinalIgnoreCase ) );
			if ( Has( "normal" ) ) return "normal";
			if ( Has( "mask", "metallic" ) ) return "mask";
			if ( Has( "albedo", "abedo", "basecolor", "basemap", "diffuse", "color" ) ) return "color";
			return "";
		}
		string want = role switch { Role.Color => "color", Role.Normal => "normal", _ => "mask" };
		// Unity's own slots hold what their names say, so only a shader's own are guessed at.
		var found = Textures.Where( t => !t.Value.Texture.IsNull && !Standard.Contains( t.Key ) )
			.OrderBy( t => t.Key, StringComparer.Ordinal ).ToList();
		// By the texture's name, its last word first (Metal_Panel_Normal before T_NoiseNormal_01), and failing that, by the
		// slot's (Shader Graph's own properties, like _BaseColor or _Normal)
		var match = found.FirstOrDefault( t => LastKind( t.Value.Texture.Name ) == want ).Key
			?? found.FirstOrDefault( t => Kind( t.Value.Texture.Name ) == want ).Key
			?? found.FirstOrDefault( t => Kind( t.Value.Texture.Name ) == "" && Kind( t.Key ) == want ).Key;
		// A colour with a name that says nothing is the first texture in a slot of the material's own that isn't noise.
		if ( match is null && role == Role.Color )
			match = found.FirstOrDefault( t => Kind( t.Value.Texture.Name ) == "" && Kind( t.Key ) == ""
				&& !t.Value.Texture.Name.Contains( "noise", StringComparison.OrdinalIgnoreCase ) ).Key;
		return match;
	}
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Formats;
using Prey.Textures;

namespace Prey.Maps;

/// <summary>What the station is covered in, for s&amp;box's standard shader. Made as they're needed, and shared by every map.</summary>
internal sealed class StationMaterials( PreyGameMount host )
{
	/// <summary>How large its textures get to be. All of the station at once has to do with smaller ones.</summary>
	public int MaxSize { get; set; } = Large;
	public const int Large = 1024, Small = 512;

	/// <summary>What the pools are filled with, which isn't one of the game's materials.</summary>
	public const string Water = "#water";

	/// <summary>A screen with one of the game's pictures on it, which comes after this.</summary>
	public const string Picture = "#picture|";

	/// <summary>A lift's panel, with where it goes after this.</summary>
	public const string Choices = MissionFile.Choices + "|";

	/// <summary>What the station's screens show while nobody uses them.</summary>
	const string Resting = "libs/ui/textures/danielle_shared_textures/attract_screen.dds";

	/// <summary>A material as read from the game, with its textures. Null for one that isn't drawn.</summary>
	internal sealed record Prepared( string Name, MaterialFile Material, TextureData Color, TextureData Surface, TextureData Glow, bool Metal );

	readonly ConcurrentDictionary<string, Lazy<MaterialFile[]>> files = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<(string Path, int Index), Lazy<Prepared>> prepared = new();
	readonly Dictionary<(string Path, int Index), Material> made = new();
	readonly HashSet<Material> blending = new();

	/// <summary>Where a material is that goes by a name, seen from the model that has it.</summary>
	public string Find( string name, string model )
	{
		if ( string.IsNullOrEmpty( name ) )
			return null;
		if ( name[0] == '#' )
			return name;
		name = name.Replace( '\\', '/' ).ToLowerInvariant();
		// One that's named after the file that it's in as well
		if ( name.IndexOf( ':' ) is > 0 and var mark )
			name = name.Substring( 0, mark );
		if ( !name.EndsWith( ".mtl", StringComparison.Ordinal ) )
			name += ".mtl";
		if ( !name.Contains( '/' ) && model is not null )
			name = model.Substring( 0, model.LastIndexOf( '/' ) + 1 ).ToLowerInvariant() + name;
		return host.Files.Exists( name ) ? name : null;
	}

	/// <summary>Any thread.</summary>
	public MaterialFile[] Read( string path ) => path is null or "" || path[0] == '#' ? Array.Empty<MaterialFile>() : files.GetOrAdd( path, x => new Lazy<MaterialFile[]>( () =>
	{
		try
		{
			return host.Files.Read( x ) is { } data ? MaterialFile.Read( data, x ) : Array.Empty<MaterialFile>();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't read {x}: {e.Message}" );
			return Array.Empty<MaterialFile>();
		}
	} ) ).Value;

	public static bool Drawn( MaterialFile material ) => material.Drawn && !material.Shader.Equals( "Nodraw", StringComparison.OrdinalIgnoreCase ) && material.Opacity > 0.01f
		// Glass that mends itself is only seen to while it does,
		// and shells that only cast shadows aren't seen at all
		&& !(material.Maps.TryGetValue( "Diffuse", out var its ) && Unseen.Any( x => its.Path.Contains( x, StringComparison.OrdinalIgnoreCase ) ));

	static readonly string[] Unseen = { "healingglass_continuous", "shadowshell", "smoketrail_" };

	/// <summary>Whether something moves over its light, or lies closer than the rest of it, so that only its mask says where that is.</summary>
	static bool ByMask( MaterialFile material ) => material.GlowsBy == "Emittance" && material.Maps.TryGetValue( "Decal", out var mask ) && material.Maps.TryGetValue( "Emittance", out var light ) && mask.Path != light.Path
		&& (light.MoveU != 0 || light.MoveV != 0 || light.TileU != mask.TileU || light.TileV != mask.TileV);

	/// <summary>Reads a material's textures, which takes a while the first time ever. Any thread.</summary>
	public Prepared Prepare( string path, int index ) => prepared.GetOrAdd( (path, index), key => new Lazy<Prepared>( () => PrepareNow( key.Path, key.Index ) ) ).Value;

	Prepared PrepareNow( string path, int index )
	{
		if ( path?.StartsWith( Picture, StringComparison.Ordinal ) == true )
		{
			var picture = path.Substring( Picture.Length );
			var shown = host.ReadTexture( Sized( picture + "|map" ), () => TextureData.Read( host, picture, MaxSize ) );
			return shown is null ? null : new Prepared( $"picture_{picture.Substring( picture.LastIndexOf( '/' ) + 1 )}", MaterialFile.Screen( picture ), shown, null, shown, false );
		}
		var all = Read( path );
		if ( all.Length == 0 )
			return null;
		var material = all[Math.Clamp( index, 0, all.Length - 1 )];
		if ( !Drawn( material ) )
			return null;

		string Map( string name )
		{
			if ( !material.Maps.TryGetValue( name, out var map ) )
				return null;
			if ( host.Files.Exists( map.Path ) )
				return map.Path;
			// The first picture of a film has one more digit than some say
			var first = map.Path.EndsWith( "0.dds", StringComparison.OrdinalIgnoreCase ) ? map.Path.Substring( 0, map.Path.Length - 4 ) + "0.dds" : null;
			return first is not null && host.Files.Exists( first ) ? first : null;
		}
		var color = Map( "Diffuse" );
		var normals = Map( "Bumpmap" );
		bool glass = IsGlass( material );
		if ( color is null && !glass && material.Overlay )
			return null;
		var glow = Glows( material ) ? Map( ByMask( material ) ? "Decal" : material.GlowsBy ?? "Emittance" ) ?? color : null;
		// Screens are given what's on them as their colour, and glow all over or with some noise
		if ( glow is not null && color is not null && IsScreen( material ) && new[] { "/defaults/", "solid_", "jitterpattern", "screen_medbay_a_emi" }.Any( x => glow.Contains( x, StringComparison.OrdinalIgnoreCase ) ) )
			glow = color;
		// Recordings can't be played here, and such a screen would be all white, or all black where the story starts them later
		if ( IsScreen( material ) && path.Contains( "/screen_cosmonaut_", StringComparison.OrdinalIgnoreCase ) )
			color = glow = Resting;
		TextureData metal = null;
		if ( !glass && material.AlphaTest <= 0 && material.Opacity > 0.995f && color is not null )
		{
			var strength = material.Specular is { Length: 3 } its ? its : new float[] { 0.04f, 0.04f, 0.04f };
			// Paint, wood and cloth mirror a twenty-fifth of the light. What mirrors more is metal
			if ( Map( "Specular" ) is { } mirrors && strength.Max() > 0.1f )
			{
				metal = Made( $"{color}|{mirrors}|{strength[0]:0.00}|{strength[1]:0.00}|{strength[2]:0.00}|metal", () => TextureData.ReadMetal( host, color, mirrors, strength, MaxSize ) );
			}
		}
		return new Prepared( $"{path}_{index}", material,
			metal ?? (color is null ? null : host.ReadTexture( Sized( color + "|map" ), () => TextureData.Read( host, color, MaxSize ) )),
			normals is null ? null : Made( $"{normals}|{material.Shininess:0}", () => TextureData.ReadSurface( host, normals, material.Shininess, MaxSize ) ),
			glow is null ? null : host.ReadTexture( Sized( glow + "|map" ), () => TextureData.Read( host, glow, MaxSize ) ), metal is not null );
	}

	/// <summary>A texture that takes a while to make. A small one is cut from the large one when an area's own map has made that before.</summary>
	TextureData Made( string name, Func<TextureData> make )
	{
		var sized = Sized( name );
		return host.ReadTexture( sized, () => sized == name ? host.Remember( name, make ) : host.Recall( sized ) ?? host.Recall( name )?.Within( MaxSize ) ?? host.Remember( sized, make ) );
	}

	string Sized( string name ) => MaxSize == Large ? name : $"{name}|{MaxSize}";

	static bool IsGlass( MaterialFile material ) => material.Shader.Contains( "Glass", StringComparison.OrdinalIgnoreCase );
	static bool IsWater( MaterialFile material ) => material.Shader.Contains( "Water", StringComparison.OrdinalIgnoreCase );
	static bool IsUnlit( MaterialFile material ) => material.Shader.ToLowerInvariant() is "arkunlit" or "arkemissive" or "monitor";

	/// <summary>A screen, which is off when it doesn't glow.</summary>
	static bool IsScreen( MaterialFile material ) => material.Shader.Equals( "Monitor", StringComparison.OrdinalIgnoreCase );

	static bool Glows( MaterialFile material )
	{
		var e = material.Emittance;
		bool strong = e is { Length: >= 4 } && MathF.Max( e[0], MathF.Max( e[1], e[2] ) ) * e[3] > 0.05f;
		return strong ? material.GlowsBy is not null || IsUnlit( material ) : IsUnlit( material ) && !IsScreen( material );
	}

	/// <summary>Whether it lies on something else. Its parts are held a little off of that.</summary>
	public bool IsOverlay( string path, int index ) => Read( path ) is { Length: > 0 } all && all[Math.Clamp( index, 0, all.Length - 1 )].Overlay;

	readonly Dictionary<string, DecalDefinition> decals = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>What's painted on walls and floors by this material. Main thread only.</summary>
	public DecalDefinition GetDecal( string path )
	{
		if ( decals.TryGetValue( path, out var known ) )
			return known;
		DecalDefinition decal = null;
		if ( Prepare( path, 0 ) is { Color: { } color } ready )
		{
			var tint = ready.Material.Diffuse;
			decal = new DecalDefinition
			{
				ColorTexture = host.UseTexture( color ),
				Width = 1,
				Height = 1,
				Tint = new Color( Gamma( tint[0] ), Gamma( tint[1] ), Gamma( tint[2] ), Math.Clamp( ready.Material.Opacity, 0, 1 ) ),
			};
		}
		return decals[path] = decal;
	}

	/// <summary>Main thread only. Null for one that isn't drawn.</summary>
	public Material Get( string path, int index )
	{
		if ( path is null )
			return null;
		if ( made.TryGetValue( (path, index), out var known ) && (known is null || known.IsValid()) )
			return known;
		return made[(path, index)] = path == Water ? CreateWater( "water", 0.4f, 0.4f ) : path.StartsWith( Choices, StringComparison.Ordinal ) ? CreateChoices( path.Substring( Choices.Length ).Split( '|' ) ) : Prepare( path, index ) is { } ready ? Create( ready ) : null;
	}

	/// <summary>Whether what's behind it is seen through it. Main thread only.</summary>
	public bool Blends( string path, int index ) => Get( path, index ) is { } material && blending.Contains( material );

	/// <summary>The game's water has a shader of its own.</summary>
	Material CreateWater( string name, float tileU, float tileV )
	{
		const string waves = "objects/environment/architecture/custom/crewqtrs/lgscene_crew_a_calvino/lgscene_generic_water_01_ddna.dds";
		var material = Material.Create( $"mount://{PreyGameMount.Id}/station/{name}.vmat", "shaders/complex.shader" );
		// There's none in space, and on another map the whole station would be lost in what that has
		material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", Texture.Create( 1, 1 ).WithData( new byte[] { 30, 62, 60, 255 } ).Finish() );
		material.Set( "g_tNormal", TextureData.ReadSurface( host, waves, 250, 512 )?.Create() ?? Defaults.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Defaults.White );
		material.Set( "g_tMetalness", Defaults.Black );
		material.Set( "g_flMetalness", 0f );
		material.Set( "g_vTexCoordScale", new Vector2( tileU, tileV ) );
		material.Set( "g_vTexCoordScrollSpeed", new Vector2( 0.02f, 0.013f ) );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		blending.Add( material );
		material.Set( "g_flOpacityScale", 0.72f );
		return material;
	}

	/// <summary>
	/// The panel in a lift, with an arrow and a name for each place that it goes to, from the top. The game draws these while it runs,
	/// so there's no picture of one to be read.
	/// </summary>
	Material CreateChoices( string[] titles )
	{
		const int width = 512, height = 944;
		var svg = new System.Text.StringBuilder( $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\"><defs><radialGradient id=\"g\" cx=\"0.5\" cy=\"0.45\" r=\"0.8\"><stop offset=\"0\" stop-color=\"#949ead\"/><stop offset=\"1\" stop-color=\"#5b6378\"/></radialGradient></defs><rect width=\"{width}\" height=\"{height}\" fill=\"url(#g)\"/>" );
		int each = height / titles.Length;
		for ( int i = 0; i < titles.Length; i++ )
		{
			bool up = titles[i].StartsWith( "Up", StringComparison.Ordinal ) || titles[i] == "Go up";
			int to = titles[i].IndexOf( " to ", StringComparison.Ordinal ), top = i * each + 22, tall = each - 44, middle = top + tall / 2;
			var name = to < 0 ? titles[i] : titles[i].Substring( to + 4 );
			svg.Append( $"<rect x=\"26\" y=\"{top}\" width=\"{width - 52}\" height=\"{tall}\" rx=\"14\" fill=\"#27324a\" fill-opacity=\"0.55\" stroke=\"#e6eefc\" stroke-width=\"4\"/>" );
			int arrow = tall > 260 ? middle - 40 : middle, x = tall > 260 ? width / 2 : 100, size = tall > 260 ? 62 : Math.Min( 40, tall / 3 );
			int tip = up ? arrow - size : arrow + size, flat = up ? arrow + size * 2 / 3 : arrow - size * 2 / 3;
			svg.Append( $"<polygon points=\"{x - size},{flat} {x + size},{flat} {x},{tip}\" fill=\"#f2f6ff\"/>" );
			int room = tall > 260 ? width - 90 : width - 210, letters = Math.Clamp( (int)(room / (Math.Max( name.Length, 1 ) * 0.58f)), 18, 54 );
			var text = name.Replace( "&", "&amp;" ).Replace( "<", "&lt;" );
			svg.Append( tall > 260 ? $"<text x=\"{width / 2}\" y=\"{middle + 90}\" text-anchor=\"middle\" " : $"<text x=\"168\" y=\"{middle + letters / 3}\" " )
				.Append( $"font-family=\"Poppins, Segoe UI, Arial, sans-serif\" font-weight=\"600\" font-size=\"{letters}\" fill=\"#f2f6ff\">{text}</text>" );
		}
		svg.Append( "</svg>" );
		Texture picture = null;
		try
		{
			using var painted = Bitmap.CreateFromSvgString( svg.ToString(), width, height );
			picture = painted?.ToTexture( true );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: couldn't draw a lift's panel: {e.Message}" );
		}
		if ( picture is null )
			return Get( Picture + Resting, 0 );
		var material = Material.Create( $"mount://{PreyGameMount.Id}/station/lift_{string.Join( "_", titles ).Replace( ' ', '_' ).ToLowerInvariant()}.vmat", "shaders/complex.shader" );
		// There's none in space, and on another map the whole station would be lost in what that has
		material.Set( "g_bFogEnabled", false );
		material.Set( "g_tColor", picture );
		material.Set( "g_tNormal", Defaults.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Defaults.White );
		material.Set( "g_tMetalness", Defaults.Black );
		material.Set( "g_flMetalness", 0f );
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tSelfIllumMask", picture );
		material.Set( "g_vSelfIllumTint", Vector3.One );
		material.Set( "g_flSelfIllumBrightness", 0.5f );
		material.Set( "g_flSelfIllumScale", 1f );
		material.Set( "g_flSelfIllumAlbedoFactor", 0f );
		return material;
	}

	Material Create( Prepared ready )
	{
		var from = ready.Material;
		// What such a one has for a colour only says where the water goes, and how fast
		if ( IsWater( from ) )
			return from.Maps.TryGetValue( "Bumpmap", out var waves ) ? CreateWater( ready.Name, waves.TileU, waves.TileV ) : CreateWater( ready.Name, 1, 1 );
		var material = Material.Create( $"mount://{PreyGameMount.Id}/station/{ready.Name}.vmat", "shaders/complex.shader" );
		// There's none in space, and on another map the whole station would be lost in what that has
		material.Set( "g_bFogEnabled", false );
		bool glass = IsGlass( from );
		material.Set( "g_tColor", host.UseTexture( ready.Color ) ?? Defaults.White );
		material.Set( "g_tNormal", host.UseTexture( ready.Surface ) ?? Defaults.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Defaults.White );
		material.Set( "g_tMetalness", Defaults.Black );
		if ( ready.Metal )
			material.SetFeature( "F_METALNESS_TEXTURE", 1 );
		else
			material.Set( "g_flMetalness", 0f );
		var tint = new Vector3( from.Diffuse[0], from.Diffuse[1], from.Diffuse[2] );
		if ( glass && from.Tint is { Length: 3 } through )
			tint *= new Vector3( through[0], through[1], through[2] );
		else if ( IsScreen( from ) && ready.Glow is null )
			tint = 0.004f;
		material.Set( "g_vColorTint", new Vector3( Gamma( tint.x ), Gamma( tint.y ), Gamma( tint.z ) ) );
		if ( from.Maps.TryGetValue( "Diffuse", out var color ) || from.Maps.TryGetValue( "Bumpmap", out color ) )
		{
			material.Set( "g_vTexCoordScale", new Vector2( color.TileU, color.TileV ) );
			material.Set( "g_vTexCoordScrollSpeed", new Vector2( color.MoveU, color.MoveV ) );
		}

		if ( glass )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			blending.Add( material );
			material.Set( "g_flOpacityScale", ready.Color is null ? 0.1f + 0.4f * Math.Clamp( from.Cloudiness, 0, 1 ) : 0.35f );
		}
		else if ( from.Opacity < 0.995f || from.Overlay || from.Additive )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			blending.Add( material );
			if ( from.Additive )
				material.SetFeature( "F_ADDITIVE_BLEND", 1 );
			material.Set( "g_flOpacityScale", from.Opacity );
		}
		else if ( from.AlphaTest > 0 )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", Math.Clamp( from.AlphaTest, 0.02f, 0.98f ) );
		}
		if ( from.TwoSided || from.AlphaTest > 0 )
			material.SetFeature( "F_RENDER_BACKFACES", 1 );

		if ( ready.Glow is not null )
		{
			var e = from.Emittance is { Length: >= 4 } its && its[3] > 0 ? its : new float[] { 1, 1, 1, 10 };
			float most = MathF.Max( MathF.Max( e[0], MathF.Max( e[1], e[2] ) ), 0.0001f );
			material.SetFeature( "F_SELF_ILLUM", 1 );
			material.Set( "g_tSelfIllumMask", host.UseTexture( ready.Glow ) );
			material.Set( "g_vSelfIllumTint", new Vector3( Gamma( e[0] / most ), Gamma( e[1] / most ), Gamma( e[2] / most ) ) );
			// The game's go from 10 to 500 times what a lit wall is, for a camera that adjusts to them. Here they're nearer each other
			material.Set( "g_flSelfIllumBrightness", Math.Clamp( MathF.Log2( MathF.Sqrt( most * e[3] / 10 ) * 1.6f ), -3f, 2.8f ) );
			material.Set( "g_flSelfIllumScale", 1f );
			material.Set( "g_flSelfIllumAlbedoFactor", 0f );
			if ( from.Glow is { } glow && !ByMask( from ) )
				material.Set( "g_vSelfIllumScrollSpeed", new Vector2( glow.MoveU, glow.MoveV ) );
		}
		return material;
	}

	static float Gamma( float x ) => x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow( x, 1 / 2.4f ) - 0.055f;
}

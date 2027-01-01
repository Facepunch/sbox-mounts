using System;
using System.IO;

namespace Source1.Vtmb;

partial class MapLoader
{
	/// <summary>Map surface shaders drawn through the ordinary material translation instead of a lightmap.</summary>
	private static bool IsUnlitSurfaceShader( string shader ) => shader is "unlitgeneric" or "vertexlitgeneric" or "unlittwotexture";

	/// <summary>
	/// The material a face draws with, or null when the face is not drawn: tool textures, missing materials, and
	/// shaders with no map-surface translation (brush decals, cables, water warp overlays).
	/// </summary>
	private Material LoadWorldMaterial( BspFile bsp, int texData, int page )
	{
		if ( _skippedTexData.Contains( texData ) )
			return null;
		if ( _worldMaterials.TryGetValue( (texData, page), out var cached ) )
			return cached;

		var name = WorldMaterialName( bsp, texData );
		if ( name.StartsWith( "tools/", StringComparison.Ordinal ) && name != "tools/toolsblack" )
			return Skip( null );
		var path = ResolveWorldMaterial( name );
		if ( path is null )
			return Skip( $"world material '{name}' is missing; its faces were not drawn" );

		try
		{
			var source = Host.GetSourceMaterial( path );
			var shader = VmtFile.NormalizeShaderName( source.Source.ShaderName );
			Material material;
			if ( VtmbWorldMaterial.IsLightmappedShader( shader ) )
				material = VtmbWorldMaterial.Create( Host, path, source, GetLightmap( page ), $"{ResourcePrefix}/materials/{texData}_{page}.vmat" );
			else if ( shader == "water" )
			{
				if ( _worldMaterials.TryGetValue( (texData, -1), out var water ) )
					return water;
				material = source.CreateMaterial( $"{ResourcePrefix}/materials/water_{texData}.vmat" );
				_waterParameters[material] = (new VmtParameters( VmtFile.SelectParameters( source.Source ), path ), source);
				page = -1;
			}
			else if ( IsUnlitSurfaceShader( shader ) )
				material = Host.LoadContentMaterial( path );
			else
				return Skip( $"world material '{name}' uses shader '{shader}', which map surfaces do not draw" );
			if ( material is null || !material.IsValid )
				return Skip( $"world material '{name}' could not be created" );
			_worldMaterials.Add( (texData, page), material );
			return material;
		}
		catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException or InvalidOperationException )
		{
			return Skip( $"world material '{name}' was not imported: {e.Message}" );
		}

		Material Skip( string warning )
		{
			if ( warning is not null )
				Warn( warning );
			_skippedTexData.Add( texData );
			return null;
		}
	}

	private static string WorldMaterialName( BspFile bsp, int texData ) => bsp.GetTexDataString( texData ).Replace( '\\', '/' ).ToLowerInvariant();

	private string ResolveWorldMaterial( string name ) => Host.ResolveContentPath( VmtFile.NormalizePath( name, ".vmt" ), ContentRoot )
		?? Host.ResolveContentPath( $"{GetBaseMaterialPath( VmtFile.NormalizePath( name, ".vmt" )[..^4] )}.vmt", ContentRoot );

	/// <summary>
	/// The texel size a face's texture coordinates are divided by. Retail divides by the material's mapping size, the size
	/// of its representative texture (<c>CMaterial::FindRepresentativeTexture</c>: the first of <c>$basetexture</c>,
	/// <c>$envmapmask</c>, <c>$bumpmap</c>, <c>$dudvmap</c>, <c>$normalmap</c>), not the texdata size vbsp compiled in.
	/// The two differ once a material is retextured after the map was compiled: the Unofficial Patch points
	/// <c>ground/streetd</c> (512x256 in the BSP) at the 1024x512 <c>streetdsan</c> with a 2x <c>$basetexturetransform</c>,
	/// so dividing by the texdata size tiled la_hub_1's crossings twice as often. Falls back to the texdata size when no
	/// texture resolves.
	/// </summary>
	private Vector2 GetMappingSize( BspFile bsp, int texData )
	{
		if ( _mappingSizes.TryGetValue( texData, out var size ) )
			return size;
		var compiled = bsp.TexDatas[texData];
		size = new Vector2( Math.Max( 1, compiled.Width ), Math.Max( 1, compiled.Height ) );
		var path = ResolveWorldMaterial( WorldMaterialName( bsp, texData ) );
		if ( path is not null )
		{
			try
			{
				var parameters = new VmtParameters( VmtFile.SelectParameters( Host.GetSourceMaterial( path ).Source ), path );
				var texture = new[] { "$basetexture", "$envmapmask", "$bumpmap", "$dudvmap", "$normalmap" }
					.Select( key => parameters.String( key ) ).FirstOrDefault( value => !string.IsNullOrWhiteSpace( value ) );
				if ( texture is not null && !texture.Trim().StartsWith( "_rt_", StringComparison.OrdinalIgnoreCase ) )
				{
					var header = Host.GetSourceTexture( VmtFile.NormalizePath( texture, ".vtf" ), SourceGameMount.GetContentRoot( path, "materials" ) ).Header;
					if ( header.Width > 0 && header.Height > 0 )
						size = new Vector2( header.Width, header.Height );
				}
			}
			catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException or KeyNotFoundException )
			{
				Log.Trace( $"world material '{path}': no mapping texture ({e.Message}); using the compiled size" );
			}
		}
		_mappingSizes.Add( texData, size );
		return size;
	}

	/// <summary>
	/// The shared material a cubemap-patched name derives from: <c>materials/maps/&lt;map&gt;/&lt;path&gt;_x_y_z</c>
	/// becomes <c>materials/&lt;path&gt;</c>.
	/// </summary>
	private static string GetBaseMaterialPath( string path )
	{
		const string mapsPrefix = "materials/maps/";
		if ( !path.StartsWith( mapsPrefix, StringComparison.OrdinalIgnoreCase ) )
			return path;
		var slash = path.IndexOf( '/', mapsPrefix.Length );
		if ( slash < 0 )
			return path;
		var realPath = path[(slash + 1)..];
		var last = realPath.LastIndexOf( '_' );
		var second = last > 0 ? realPath.LastIndexOf( '_', last - 1 ) : -1;
		var first = second > 0 ? realPath.LastIndexOf( '_', second - 1 ) : -1;
		if ( first > 0 && int.TryParse( realPath.AsSpan( first + 1, second - first - 1 ), out _ )
			&& int.TryParse( realPath.AsSpan( second + 1, last - second - 1 ), out _ ) && int.TryParse( realPath.AsSpan( last + 1 ), out _ ) )
			realPath = realPath[..first];
		return $"materials/{realPath}";
	}
}

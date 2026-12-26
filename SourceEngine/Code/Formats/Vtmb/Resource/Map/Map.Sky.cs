using System;
using System.IO;

namespace Source1.Vtmb;

partial class MapLoader
{
	/// <summary>Keeps the sky material alive for as long as this map's built scene may be loaded.</summary>
	private Material _sky;

	private static readonly string[] SkySuffixes = ["rt", "lf", "bk", "ft", "up", "dn"];

	/// <summary>
	/// The worldspawn <c>skyname</c> as a 2D sky. Every Bloodlines sky face is an <c>UnlitGeneric</c> material that
	/// reaches the screen at its texel value, so the faces are resampled into a cube unscaled. The engine's sky shader
	/// reads its cube as linear (it expects HDR), so the sRGB texels are decoded to linear and stored as half floats;
	/// stored as they were, they came out gamma-encoded twice, la_hub_1's near-black purple sky as a bright violet.
	/// </summary>
	private void BuildSky( BspFile bsp, GameObject root )
	{
		var name = bsp.Entities.FirstOrDefault( entity => entity.ClassName.Equals( "worldspawn", StringComparison.OrdinalIgnoreCase ) )?.Get( "skyname" );
		if ( string.IsNullOrWhiteSpace( name ) )
			return;
		try
		{
			var material = CreateSkyMaterial( name.Trim() );
			var sky = new GameObject( false, "skybox" ) { Parent = root, IsStatic = true };
			var component = sky.AddComponent<SkyBox2D>();
			component.SkyIndirectLighting = false;
			component.SkyMaterial = material;
			sky.Enabled = true;
		}
		catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException or InvalidOperationException )
		{
			Warn( $"sky '{name}' was not imported: {e.Message}" );
		}
	}

	private Material CreateSkyMaterial( string name )
	{
		var faces = new (Vector4[] Pixels, VtfHeader Header)[6];
		var size = 0;
		for ( var i = 0; i < faces.Length; i++ )
		{
			var path = Host.ResolveContentPath( VmtFile.NormalizePath( $"skybox/{name}{SkySuffixes[i]}", ".vmt" ), ContentRoot )
				?? throw new FileNotFoundException( $"sky face '{name}{SkySuffixes[i]}' is missing" );
			var vmt = Host.GetSourceMaterial( path ).Source;
			var texture = new VmtParameters( VmtFile.SelectParameters( vmt ), path ).String( "$basetexture" )
				?? throw new InvalidDataException( $"sky face '{path}' has no $basetexture" );
			var source = Host.GetSourceTexture( VmtFile.NormalizePath( texture, ".vtf" ), ContentRoot );
			var vtf = source.ReadTexture( 0 );
			var pixels = vtf.ReadRgbaPixels( 0, (0, 0, vtf.Header.Width, vtf.Header.Height) );
			for ( var p = 0; p < pixels.Length; p++ )
				pixels[p] = new Vector4( SrgbToLinear( pixels[p].x ), SrgbToLinear( pixels[p].y ), SrgbToLinear( pixels[p].z ), 1 );
			faces[i] = (pixels, vtf.Header);
			size = Math.Max( size, Math.Max( vtf.Header.Width, vtf.Header.Height ) );
		}

		var faceTexels = size * size * 4;
		var texels = new Half[faceTexels * 6];
		for ( var i = 0; i < faces.Length; i++ )
			WriteSkyFace( texels.AsSpan( i * faceTexels, faceTexels ), size, faces[i].Pixels, faces[i].Header, i );
		var bytes = new byte[texels.Length * sizeof( ushort )];
		Buffer.BlockCopy( Array.ConvertAll( texels, BitConverter.HalfToUInt16Bits ), 0, bytes, 0, bytes.Length );

		var texturePath = $"{ResourcePrefix}/sky";
		var cube = Texture.CreateCube( size, size ).WithFormat( ImageFormat.RGBA16161616F ).WithName( texturePath ).WithData( bytes, bytes.Length ).Finish();
		if ( cube is null || !cube.IsValid || cube.IsError )
			throw new InvalidOperationException( "could not create the sky texture" );
		// Named, not anonymous: the scene is serialised and reloaded, and SkyBox2D finds its material by name.
		var material = Material.Create( $"{texturePath}.vmat", "shaders/sky.shader", anonymous: false )
			?? throw new InvalidOperationException( "could not create the sky material" );
		material.Set( "g_tSkyTexture", cube );
		material.Set( "SkyTexture", cube );
		// The built scene names the material rather than holding it, and loading that scene looks it up by name. Unheld, it
		// can be freed first, and the lookup falls through to a file that doesn't exist and leaves the engine's default sky.
		_sky = material;
		return material;
	}

	private static float SrgbToLinear( float value ) => value <= 0.04045f ? value / 12.92f : MathF.Pow( (value + 0.055f) / 1.055f, 2.4f );

	/// <summary>
	/// Resamples one Source sky face, already linear, into its half-float cube face; faces may be smaller than the cube
	/// (often the bottom).
	/// </summary>
	private static void WriteSkyFace( Span<Half> output, int size, Vector4[] pixels, VtfHeader header, int index )
	{
		var width = header.Width;
		var height = header.Height;
		for ( var y = 0; y < size; y++ )
		{
			for ( var x = 0; x < size; x++ )
			{
				var u = (x + 0.5f) / size;
				var v = (y + 0.5f) / size;
				var uv = index switch
				{
					0 or 4 or 5 => new Vector2( v, u ),
					1 => new Vector2( 1 - v, 1 - u ),
					2 => new Vector2( u, 1 - v ),
					_ => new Vector2( 1 - u, v )
				};
				var sx = Math.Clamp( uv.x * width - 0.5f, 0, width - 1 );
				var sy = Math.Clamp( uv.y * height - 0.5f, 0, height - 1 );
				int x0 = (int)sx, y0 = (int)sy;
				int x1 = Math.Min( x0 + 1, width - 1 ), y1 = Math.Min( y0 + 1, height - 1 );
				var top = Vector4.Lerp( pixels[x0 + y0 * width], pixels[x1 + y0 * width], sx - x0 );
				var bottom = Vector4.Lerp( pixels[x0 + y1 * width], pixels[x1 + y1 * width], sx - x0 );
				var color = Vector4.Lerp( top, bottom, sy - y0 );
				var offset = (y * size + x) * 4;
				output[offset] = (Half)color.x;
				output[offset + 1] = (Half)color.y;
				output[offset + 2] = (Half)color.z;
				output[offset + 3] = (Half)1f;
			}
		}
	}

	/// <summary>
	/// The 3D skybox, built into the map. Bloodlines draws the <c>sky_camera</c>'s area first, scaled about the camera,
	/// and lets the world's sky faces reveal it. s&amp;box composites a 3D skybox only where the world drew nothing,
	/// which leaves every part of the map behind a sky brush in front of it. So the skybox area is rebuilt here as
	/// ordinary geometry at its true size and place, <c>scale * (v - origin)</c>: it sorts against the world by
	/// depth, covers what lies behind it, and gets its parallax for free. It has no collision.
	/// </summary>
	private void BuildSkybox( BspFile bsp, GameObject root )
	{
		var camera = bsp.SkyCamera;
		if ( camera is null )
			return;
		var scale = Math.Max( 1, camera.Integer( "scale", 16 ) );
		var content = new GameObject( true, "3d skybox" )
		{
			Parent = root,
			IsStatic = true,
			LocalPosition = -camera.Vector( "origin" ) * scale,
			LocalScale = new Vector3( scale )
		};
		content.Tags.Add( "skybox" );
		// Cameras in a region that sees no sky leave it out (SourceRegionMap).
		content.Tags.Add( SourceRegionMap.SkyboxTag );
		var world = new GameObject( true, "world" )
		{
			Parent = content,
			IsStatic = true
		};
		world.Tags.Add( "world" );

		// Lightmap pages and world materials are per pass: page numbers restart for the skybox faces.
		skybox = true;
		_skyboxScale = scale;
		_worldMaterials.Clear();
		_brushModels.Clear();
		try
		{
			_faceSurfaces = BuildLightmaps( bsp );
			BuildWorldGeometry( bsp, world );
			BuildEntities( bsp, content );
		}
		finally
		{
			skybox = false;
			_skyboxScale = 1;
		}
	}
}

using System;
using System.Buffers.Binary;

namespace Source1;

internal sealed partial class RespawnAssets
{
	/// <summary>
	/// A VPK UnlitTwoTexture material the paks lack. $addlayers VMTs are Respawn's layered materials (like the fake sky
	/// screen on mp_coliseum's dome): layer 1 is $basetexture and layer 2 is $texture2, each tinted by its $layercolorN and
	/// $layeralphaN, weighted by its fresnel ($fresnelN's sharpness, and its strength facing the view and at grazing
	/// angles), and the two are added; a cubemap $texture2 (the dome's skies/skycube) is a sky, looked up along the view.
	/// Other UnlitTwoTexture VMTs get a basic multiply of $basetexture and $texture2, tinted by $color and $color2. Null
	/// for any other VMT, or for a non-$addlayers VMT using $alphatest, $vertexcolor, $vertexalpha, $ignorez or a Proxies
	/// block, which the generic VMT loader handles instead.
	/// </summary>
	public Material LoadLayeredMaterial( string name, string resourceName, Func<string, Stream> open )
	{
		VmtFile vmt;
		try { vmt = VmtFile.Load( $"materials/{NormalizeName( name )}.vmt", file => open( file ) ?? throw new FileNotFoundException( file ) ); }
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException ) { return null; }
		if ( VmtFile.NormalizeShaderName( vmt.ShaderName ) != "unlittwotexture" )
			return null;
		var p = new VmtParameters( vmt.Root.Values, name );
		var addLayers = p.Boolean( "$addlayers" );
		var hasUnsupportedParameter = p.Contains( "$alphatest" ) || p.Contains( "$vertexcolor" )
			|| p.Contains( "$vertexalpha" ) || p.Contains( "$ignorez" );
		var hasProxies = vmt.Root.GetBlock( "Proxies" ) is not null;
		if ( !addLayers && (hasUnsupportedParameter || hasProxies) )
			return null;
		if ( TryGetCachedMaterial( resourceName, out var cached ) )
			return cached;
		var material = Material.Create( resourceName, "shaders/source1/r2_layers.shader", anonymous: false );
		var additive = p.Boolean( "$additive" );
		var alpha = p.Boolean( "$noalphamod" ) ? 1f : Math.Clamp( p.Float( "$alpha", 1f ), 0f, 1f );
		var translucent = additive || p.Boolean( "$translucent" ) || (!addLayers && alpha < 1f);
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE", additive ? 1 : 0 );
		material.SetFeature( "F_DOUBLE_SIDED", p.Boolean( "$nocull" ) ? 1 : 0 );
		if ( translucent )
		{
			material.Attributes.Set( "translucent", 1 );
			material.Attributes.Set( "DoNotCastShadows", 1 );
		}
		var colorTexture = LoadVpkTexture( p.String( "$basetexture" ), open, out _ );
		material.Set( "g_tColor", colorTexture ?? Texture.White );
		var secondTexture = LoadVpkTexture( p.String( "$texture2" ), open, out var cube );
		var useCube = cube && secondTexture is not null;
		material.SetFeature( "F_TEXTURE2_CUBE", useCube ? 1 : 0 );
		material.Set( useCube ? "g_tTexture2Cube" : "g_tTexture2", secondTexture ?? (addLayers ? Texture.Black : Texture.White) );
		TrackMaterialTextures( material, new[] { colorTexture, secondTexture }.Where( t => t is not null ).ToArray() );
		material.Set( "g_flMultiplyLayers", addLayers ? 0f : 1f );
		material.Set( "g_flAlpha", alpha );
		if ( addLayers )
		{
			for ( var layer = 1; layer <= 2; layer++ )
			{
				// VMT colours are gamma space; layer colours can be over 1 (the dome's sky is 2.2), so only the shape is converted.
				var color = p.Vector( $"$layercolor{layer}", Vector3.One );
				material.Set( $"g_vLayer{layer}Color", new Vector3( Linear( color.x ), Linear( color.y ), Linear( color.z ) ) * p.Float( $"$layeralpha{layer}", 1 ) );
				var fresnel = p.Boolean( layer == 1 ? "$fresnel" : "$fresnel2" );
				material.Set( $"g_vLayer{layer}Fresnel", fresnel
					? new Vector3( p.Float( $"$fresnelsharpness{layer}", 1 ), p.Float( $"$fresnelinnerstrength{layer}", 1 ), p.Float( $"$fresnelouterstrength{layer}", 1 ) )
					: new Vector3( 1, 1, 1 ) );
			}
		}
		else
		{
			var tint = p.Vector( "$color", Vector3.One ) * p.Vector( "$color2", Vector3.One );
			material.Set( "g_vLayer1Color", new Vector3( Linear( tint.x ), Linear( tint.y ), Linear( tint.z ) ) );
		}
		_weakMaterials[resourceName] = new WeakReference<Material>( material );
		return material;

		static float Linear( float value ) => MathF.Pow( MathF.Max( value, 0 ), 2.2f );
	}

	/// <summary>A VPK texture by its VMT path, and whether it's a cubemap (VTF flag 0x4000).</summary>
	private static Texture LoadVpkTexture( string path, Func<string, Stream> open, out bool cube )
	{
		const int VtfHeaderReadBytes = 56;
		const uint EnvmapFlag = 0x4000;
		const int Bc6hFormat = 66;
		cube = false;
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;
		path = $"materials/{NormalizeName( path ).ToLowerInvariant()}.vtf";
		using ( var stream = open( path ) )
		{
			if ( stream is null )
				return null;
			Span<byte> header = stackalloc byte[VtfHeaderReadBytes];
			stream.ReadExactly( header );
			cube = (BinaryPrimitives.ReadUInt32LittleEndian( header[20..] ) & EnvmapFlag) != 0;
			var format = BinaryPrimitives.ReadInt32LittleEndian( header[52..] );
			if ( format == Bc6hFormat && cube )
			{
				using var buffer = new MemoryStream();
				buffer.Write( header );
				stream.CopyTo( buffer );
				return ReadFirstCubemapVtf( buffer.ToArray(), $"source1/r2/{path}.vtex" );
			}
		}
		return Texture.Load( $"mount://r2/{path}.vtex" );
	}

	/// <summary>Reads frame 0 of a Respawn BC6H cubemap VTF (7.5, format 66), trimming sub-4x4 tail mips.</summary>
	private static Texture ReadFirstCubemapVtf( byte[] vtf, string name )
	{
		const uint VtfMagic = 0x00465456;
		const uint EnvmapFlag = 0x4000;
		const int Bc6hFormat = 66;
		const uint ImageResourceTag = 0x30;
		if ( vtf.Length < 80 || BinaryPrimitives.ReadUInt32LittleEndian( vtf ) != VtfMagic )
			return null;
		int width = BinaryPrimitives.ReadUInt16LittleEndian( vtf.AsSpan( 16 ) );
		int height = BinaryPrimitives.ReadUInt16LittleEndian( vtf.AsSpan( 18 ) );
		var flags = BinaryPrimitives.ReadUInt32LittleEndian( vtf.AsSpan( 20 ) );
		int frames = BinaryPrimitives.ReadUInt16LittleEndian( vtf.AsSpan( 24 ) );
		var format = BinaryPrimitives.ReadInt32LittleEndian( vtf.AsSpan( 52 ) );
		int mips = vtf[56];
		if ( format != Bc6hFormat || (flags & EnvmapFlag) == 0 || width < 1 || width != height || frames < 1 || mips < 1 )
			return null;

		var resources = BinaryPrimitives.ReadInt32LittleEndian( vtf.AsSpan( 68 ) );
		var offset = -1;
		for ( var r = 0; r < resources && 80 + r * 8 + 8 <= vtf.Length; r++ )
		{
			if ( (BinaryPrimitives.ReadUInt32LittleEndian( vtf.AsSpan( 80 + r * 8 ) ) & 0xFFFFFF) == ImageResourceTag )
				offset = BinaryPrimitives.ReadInt32LittleEndian( vtf.AsSpan( 84 + r * 8 ) );
		}
		int FaceBytes( int mip ) => Math.Max( 1, (Math.Max( 1, width >> mip ) + 3) / 4 ) * Math.Max( 1, (Math.Max( 1, height >> mip ) + 3) / 4 ) * 16;
		long total = 0;
		for ( var mip = 0; mip < mips; mip++ )
			total += (long)FaceBytes( mip ) * 6 * frames;
		if ( offset < 0 || offset + total > vtf.Length )
			return null;

		var uploadMips = 1;
		while ( uploadMips < mips
			&& Math.Max( 1, width >> uploadMips ) >= 4
			&& Math.Max( 1, height >> uploadMips ) >= 4 )
		{
			uploadMips++;
		}
		var lastMip = uploadMips - 1;

		var uploadBytes = 0;
		for ( var mip = 0; mip <= lastMip; mip++ )
			uploadBytes += FaceBytes( mip ) * 6;

		var data = new byte[uploadBytes];
		int source = offset, written = 0;
		for ( var mip = mips - 1; mip >= 0; mip-- )
		{
			var cubeBytes = FaceBytes( mip ) * 6;
			if ( mip <= lastMip )
			{
				vtf.AsSpan( source, cubeBytes ).CopyTo( data.AsSpan( written ) );
				written += cubeBytes;
			}
			source += cubeBytes * frames;
		}
		return Texture.CreateCube( width, height, ImageFormat.BC6H ).WithName( name ).WithData( data ).WithMips( uploadMips ).Finish();
	}
}

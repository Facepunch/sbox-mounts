using System;
using System.Buffers.Binary;

namespace Source1;

internal sealed partial class RespawnAssets
{
	/// <summary>
	/// A VPK material the paks lack whose VMT is Respawn's layered UnlitTwoTexture ($addlayers), like the fake sky screen
	/// on mp_coliseum's dome: each texture tinted by its $layercolorN and $layeralphaN, weighted by its fresnel ($fresnelN's
	/// sharpness, and its strength facing the view and at grazing angles), and the two added. A cubemap $texture2 (the
	/// dome's skies/skycube) is a sky, looked up along the view. Null for any other VMT.
	/// </summary>
	public Material LoadLayeredMaterial( string name, string resourceName, Func<string, Stream> open )
	{
		VmtFile vmt;
		try { vmt = VmtFile.Load( $"materials/{NormalizeName( name )}.vmt", file => open( file ) ?? throw new FileNotFoundException( file ) ); }
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException ) { return null; }
		if ( VmtFile.NormalizeShaderName( vmt.ShaderName ) != "unlittwotexture" )
			return null;
		var p = new VmtParameters( vmt.Root.Values, name );
		if ( !p.Boolean( "$addlayers" ) )
			return null;
		return _materials.GetOrAdd( resourceName, key =>
		{
			var material = Material.Create( resourceName, "shaders/source1/r2_layers.shader", anonymous: false );
			var additive = p.Boolean( "$additive" );
			material.SetFeature( "F_TRANSLUCENT", additive || p.Boolean( "$translucent" ) ? 1 : 0 );
			material.SetFeature( "F_ADDITIVE", additive ? 1 : 0 );
			material.SetFeature( "F_DOUBLE_SIDED", p.Boolean( "$nocull" ) ? 1 : 0 );
			material.Set( "g_tColor", LoadVpkTexture( p.String( "$basetexture" ), open, out _ ) ?? Texture.White );
			var texture2 = LoadVpkTexture( p.String( "$texture2" ), open, out var cube ) ?? Texture.Black;
			material.SetFeature( "F_TEXTURE2_CUBE", cube ? 1 : 0 );
			material.Set( cube ? "g_tTexture2Cube" : "g_tTexture2", texture2 );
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
			return material;
		} );

		static float Linear( float value ) => MathF.Pow( MathF.Max( value, 0 ), 2.2f );
	}

	/// <summary>A VPK texture by its VMT path, and whether it's a cubemap (VTF flag 0x4000).</summary>
	private static Texture LoadVpkTexture( string path, Func<string, Stream> open, out bool cube )
	{
		cube = false;
		if ( string.IsNullOrWhiteSpace( path ) )
			return null;
		path = $"materials/{NormalizeName( path ).ToLowerInvariant()}.vtf";
		using ( var stream = open( path ) )
		{
			if ( stream is null )
				return null;
			Span<byte> header = stackalloc byte[24];
			stream.ReadExactly( header );
			cube = (BinaryPrimitives.ReadUInt32LittleEndian( header[20..] ) & 0x4000) != 0;
		}
		return Texture.Load( $"mount://r2/{path}.vtex" );
	}
}

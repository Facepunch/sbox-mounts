namespace Source1;

internal sealed partial class SourceMaterialBuilder
{
	private Material CreateInfectedProp( string name )
	{
		// Legacy infected models use a conventional diffuse map instead of palette-encoded masks.
		if ( parameters.Boolean( "$disablevariation" ) )
			return CreateSurface( "vertexlitgeneric", parameters, transforms, alpha, animation, name );

		if ( string.IsNullOrWhiteSpace( parameters.String( "$basetexture" ) ) || string.IsNullOrWhiteSpace( parameters.String( "$gradienttexture" ) ) )
			throw new InvalidDataException( $"{FullPath}: palette-based Infected materials require $basetexture and $gradienttexture." );

		var material = CreateShaderMaterial( "shaders/source1/infected_prop.shader", name );
		LoadSurfaceTexture( parameters.String( "$basetexture" ), parameters.Integer( "$frame" ) ).Bind( material, "g_tMasks" );
		LoadSurfaceTexture( parameters.String( "$gradienttexture" ), 0 ).Bind( material, "g_tPalette", clamp: true );
		var skin = parameters.Integer( "$skintintgradient" );
		var clothes = parameters.Integer( "$colortintgradient", 8 );
		material.Set( "g_vPaletteRows", (new Vector2( skin, clothes ) + new Vector2( 0.5f )) / 16 );
		var sheet = parameters.Integer( "$sheetindex" );
		material.Set( "g_vSheetOffset", new Vector2( sheet & 1, (sheet >> 1) & 1 ) * 0.5f );
		material.Set( "g_vBloodRange", parameters.Pair( "$bloodmaskrange", new Vector2( 0, 1 ) ) );
		material.Set( "g_vBloodColor", parameters.Vector( "$bloodcolor", new Vector3( 0.15f, 0, 0 ) ) );
		material.Set( "g_vPhongExponents", new Vector3( parameters.Float( "$defaultphongexponent", 30 ),
			parameters.Float( "$skinphongexponent", 16 ), parameters.Float( "$bloodphongexponent", 100 ) ) );
		// Only a _wounded skin ($wounded) cuts the wounds InfectedWounds places; the game swaps to it on the first one
		var cutout = parameters.String( "$woundcutouttexture" );
		var wounded = parameters.Boolean( "$wounded" ) && !string.IsNullOrWhiteSpace( cutout );
		material.SetFeature( "F_ALPHA_TEST", wounded ? 1 : 0 );
		if ( wounded )
		{
			LoadSurfaceTexture( cutout, 0 ).Bind( material, "g_tWoundCutout", clamp: true );
			material.Set( "g_vCutoutParams", new Vector3( parameters.Float( "$cutoutdecalfalloff", 1 ),
				parameters.Float( "$cutoutdecalmappingscale", 1 ), parameters.Float( "$cutouttexturebias", 0 ) ) );
		}
		var detail = parameters.String( "$detail" );
		var blend = parameters.Float( "$detailblendfactor", 1 );
		if ( !string.IsNullOrWhiteSpace( detail ) && blend > 0 )
		{
			LoadSurfaceTexture( detail, parameters.Integer( "$detailframe" ) ).Bind( material, "g_tDetail" );
			material.Set( "g_vDetailParams", new Vector2( parameters.Float( "$detailscale", 1 ), blend ) );
		}
		return material;
	}
}

using System;
using System.IO;

namespace Source1.Vtmb;

/// <summary>
/// Builds a lightmapped Bloodlines world material (<c>shaders/source1/vtmb_world.shader</c>) backed by a
/// VBSP v17 lightmap atlas page, reusing <see cref="Source1"/>'s VMT and texture loaders.
/// </summary>
internal static class VtmbWorldMaterial
{
	internal static bool IsLightmappedShader( string shader ) =>
		shader is "lightmappedgeneric" or "worldvertextransition";

	internal static Material Create( Mount host, string path, SourceMaterial source, Texture lightmap, string resourceName )
	{
		var parameters = new VmtParameters( VmtFile.SelectParameters( source.Source ), path );
		var shaderName = VmtFile.NormalizeShaderName( source.Source.ShaderName );
		var contentRoot = SourceGameMount.GetContentRoot( path, "materials" );

		var material = Material.Create( resourceName, "shaders/source1/vtmb_world.shader", anonymous: false )
			?? throw new InvalidOperationException( $"Could not create '{path}' using shaders/source1/vtmb_world.shader." );

		material.Set( "g_tLightmap", lightmap );
		material.Attributes.Set( "PhysicsSurfaceProperties", host.GetSurfaceBindingName( parameters.String( "$surfaceprop", "default" ), path ) );

		var color = Load( "$basetexture", "$frame" );
		var color2 = shaderName == "worldvertextransition" ? Load( "$basetexture2", "$frame2" ) : null;
		material.Set( "g_tColor", color?.Texture ?? Texture.White );
		if ( color2 is not null )
			material.Set( "g_tColor2", color2.Value.Texture );

		var alpha = Math.Clamp( parameters.Float( "$alpha", 1f ), 0f, 1f );
		var selfIllum = parameters.Boolean( "$selfillum" ) && color?.HasAlpha == true;
		var alphaTest = parameters.Boolean( "$alphatest" ) && !selfIllum;
		var translucent = !alphaTest && !selfIllum && (alpha < 1f || parameters.Boolean( "$additive" )
			|| (parameters.Boolean( "$translucent" ) && color?.HasAlpha == true));

		material.SetFeature( "F_BLEND", color2 is not null ? 1 : 0 );
		material.SetFeature( "F_SELFILLUM", selfIllum ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", alphaTest ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE_BLEND", translucent && parameters.Boolean( "$additive" ) ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", parameters.Boolean( "$nocull" ) ? 1 : 0 );
		material.Set( "g_flVtmbBaseAlphaPresent", color?.HasAlpha == true ? 1f : 0f );
		material.Set( "g_flVtmbBase2AlphaPresent", color2?.HasAlpha == true ? 1f : 0f );
		material.Set( "g_flVtmbAlpha", alpha );
		material.Set( "g_flVtmbAlphaTestReference", Math.Clamp( parameters.Float( "$alphatestreference", 0.5f ), 0f, 1f ) );
		material.Set( "g_vVtmbColorTint", ToLinear( parameters.Vector( "$color", Vector3.One ) ) );
		material.Set( "g_flVtmbNoFog", parameters.Boolean( "$nofog" ) ? 1f : 0f );

		var baseTransform = ReadTransform( parameters.String( "$basetexturetransform" ) );
		BindTransform( material, "Base", baseTransform );
		var base2Raw = parameters.String( "$basetexturetransform2" );
		BindTransform( material, "Base2", string.IsNullOrWhiteSpace( base2Raw ) ? baseTransform : ReadTransform( base2Raw ) );

		BindEnvironment( material, color, selfIllum );
		return material;

		(Texture Texture, bool HasAlpha, bool IsCube)? Load( string key, string frameKey )
		{
			var texPath = parameters.String( key );
			if ( string.IsNullOrWhiteSpace( texPath ) )
				return null;
			try
			{
				var texSource = host.GetSourceTexture( texPath, contentRoot );
				var isCube = texSource.FaceCount > 1;
				if ( isCube )
					return null;
				var frame = Math.Clamp( parameters.Integer( frameKey ), 0, Math.Max( 0, texSource.FrameCount - 1 ) );
				var tex = texSource.GetFrame( frame );
				if ( tex is null || !tex.IsValid || tex.IsError )
					return null;
				return (tex, HasAlphaFormat( texSource.Header.HiResFormat ), false);
			}
			catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{path}: {key} '{texPath}' was not loaded: {e.Message}" );
				return null;
			}
		}

		void BindEnvironment( Material mat, (Texture Texture, bool HasAlpha, bool IsCube)? baseTex, bool isSelfIllum )
		{
			var envPath = parameters.String( "$envmap" );
			if ( string.IsNullOrWhiteSpace( envPath ) )
				return;

			var tint = parameters.Vector( "$envmaptint", Vector3.One );
			if ( tint.LengthSquared <= 1e-6f )
				return;

			var cube = envPath.Trim().Equals( "env_cubemap", StringComparison.OrdinalIgnoreCase )
				? null : LoadBakedCube( host, envPath, contentRoot );

			mat.SetFeature( "F_ENVMAP", 1 );
			mat.Set( "g_flVtmbHasEnvCube", cube is not null ? 1f : 0f );
			if ( cube is not null )
				mat.Set( "g_tEnvCube", cube );
			mat.Set( "g_vVtmbEnvTint", tint );
			// Bloodlines draws bumped reflections as an additive pass outside the baked lightmap.
			var bumped = !string.IsNullOrWhiteSpace( parameters.String( "$bumpmap" ) );
			mat.Set( "g_flVtmbEnvSpecular", bumped ? 1f : 0f );
			mat.Set( "g_flVtmbEnvContrast", Math.Clamp( parameters.Float( "$envmapcontrast" ), 0f, 1f ) );

			var mask = Load( "$envmapmask", "$envmapmaskframe" );
			if ( mask is not null )
			{
				mat.Set( "g_tEnvMask", mask.Value.Texture );
				mat.Set( "g_nVtmbEnvMask", 1 );
				var maskRaw = parameters.String( "$envmapmasktransform" );
				BindTransform( mat, "EnvMask", string.IsNullOrWhiteSpace( maskRaw ) ? baseTransform : ReadTransform( maskRaw ) );
			}
			else if ( parameters.Boolean( "$basealphaenvmapmask" ) && !isSelfIllum && baseTex?.HasAlpha == true )
			{
				mat.Set( "g_nVtmbEnvMask", 2 );
			}
		}
	}

	private static Texture LoadBakedCube( Mount host, string path, string contentRoot )
	{
		try
		{
			var source = host.GetSourceTexture( path, contentRoot );
			return source.FaceCount > 1 && source.GetFrame( 0 ) is { IsValid: true, IsError: false } cube ? cube : null;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"Cubemap '{path}' was not loaded: {e.Message}" );
			return null;
		}
	}

	private static bool HasAlphaFormat( VtfFormat format ) => format is
		VtfFormat.RGBA8888 or VtfFormat.ABGR8888 or VtfFormat.ARGB8888 or VtfFormat.BGRA8888 or VtfFormat.BGRA4444 or VtfFormat.BGRA5551
		or VtfFormat.DXT1_ONEBITALPHA or VtfFormat.DXT3 or VtfFormat.DXT5 or VtfFormat.IA88 or VtfFormat.A8 or VtfFormat.RGBA16161616F or VtfFormat.RGBA16161616;

	private static Vector3 ToLinear( Vector3 value ) => new(
		MathF.Pow( Math.Max( 0f, value.x ), 2.2f ),
		MathF.Pow( Math.Max( 0f, value.y ), 2.2f ),
		MathF.Pow( Math.Max( 0f, value.z ), 2.2f ) );

	private readonly record struct UvTransform( Vector2 Center, Vector2 Scale, float Rotate, Vector2 Translate );

	private static UvTransform ReadTransform( string value )
	{
		var center = new Vector2( 0.5f, 0.5f );
		var scale = Vector2.One;
		var rotate = 0f;
		var translate = Vector2.Zero;
		if ( string.IsNullOrWhiteSpace( value ) )
			return new( center, scale, rotate, translate );

		var tokens = value.Split( [' ', '\t'], StringSplitOptions.RemoveEmptyEntries );
		for ( var i = 0; i < tokens.Length; i++ )
		{
			switch ( tokens[i].ToLowerInvariant() )
			{
				case "center" when i + 2 < tokens.Length && TryFloat( tokens[i + 1], out var cx ) && TryFloat( tokens[i + 2], out var cy ):
					center = new( cx, cy );
					i += 2;
					break;
				case "scale" when i + 2 < tokens.Length && TryFloat( tokens[i + 1], out var sx ) && TryFloat( tokens[i + 2], out var sy ):
					scale = new( sx, sy );
					i += 2;
					break;
				case "rotate" when i + 1 < tokens.Length && TryFloat( tokens[i + 1], out var r ):
					rotate = r;
					i += 1;
					break;
				case "translate" when i + 2 < tokens.Length && TryFloat( tokens[i + 1], out var tx ) && TryFloat( tokens[i + 2], out var ty ):
					translate = new( tx, ty );
					i += 2;
					break;
			}
		}
		return new( center, scale, rotate, translate );
	}

	private static bool TryFloat( string s, out float value ) =>
		float.TryParse( s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value );

	private static void BindTransform( Material material, string prefix, UvTransform t )
	{
		var radians = t.Rotate * (MathF.PI / 180f);
		var cos = MathF.Cos( radians );
		var sin = MathF.Sin( radians );
		var u = new Vector3( t.Scale.x * cos, t.Scale.x * -sin,
			t.Translate.x + t.Center.x - t.Scale.x * (cos * t.Center.x - sin * t.Center.y) );
		var v = new Vector3( t.Scale.y * sin, t.Scale.y * cos,
			t.Translate.y + t.Center.y - t.Scale.y * (sin * t.Center.x + cos * t.Center.y) );
		material.Set( $"g_vSource{prefix}TransformU", u );
		material.Set( $"g_vSource{prefix}TransformV", v );
	}
}

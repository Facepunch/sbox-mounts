using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>Turns the materials of effects, which glow or fade instead of being lit, into inputs of warframe_fx.shader.</summary>
internal static class FxMaterials
{
	static readonly FxCache<string, Material> _materials = new();
	static readonly FxCache<string, FxSprite> _sprites = new();
	static readonly FxCache<string, Texture> _directions = new();
	static readonly FxCache<string, Stack<Material>> _spare = new();
	static readonly FxCache<string, string> _textures = new(), _hidden = new();
	static Material _invisible;

	/// <summary>The shaders of the game that light nothing. Those that distort what is behind them are not here, because warframe_fx.shader can't.</summary>
	static readonly HashSet<string> _shaders =
	[
		"CombinerFXFill", "Emissive", "ParticleShading", "BeamShading", "ProceduralWeaponTrails", "GPUParticlesDraw", "GPUParticlesShading",
		"FlowMappedSprite", "SmokeSpriteShading", "ExplosionSpriteShading", "BloodSprite", "MetaBallSprite", "LensFlare", "Glint"
	];

	/// <summary>
	/// A material for a mesh, a trail or a beam. Returns null when the game has no such material, or it only distorts what is behind it.
	/// It is shared, so nothing may change it. Models need it as MaterialOverride, because they are not translucent with it on a slot. The engine's lines and trails can use it as well, and so can a ribbon of triangles in
	/// world space that sets the attribute SamplerIndex to 0. Its texture coordinates go along the line in x, and across it in y.
	/// </summary>
	/// <param name="changes">Values by the name of the property without its prefix, such as UnlitAtten. Can be null.</param>
	public static Material Create( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes = null )
		=> string.IsNullOrEmpty( path ) ? null : _materials.Get( mount, KeyOf( path, changes ), () => Build( mount, path, changes ) );

	/// <summary>The material of a piece of rock or metal that an effect throws around, or null for anything else.</summary>
	public static Material Solid( WarframeMount mount, string path )
		=> string.IsNullOrEmpty( path ) ? null : _materials.Get( mount, $"{path}?lit", () => new Source( mount, path, null ).Shader is "PBRFill" or "EffectsPBRFill" ? MaterialBuilder.Create( mount, path ) : null );

	/// <summary>Whether a material only bends or lights what is behind it, which this mount can't show. As anything else it would be a solid shape.</summary>
	public static bool IsHidden( WarframeMount mount, string path )
		=> !string.IsNullOrEmpty( path ) && _hidden.Get( mount, path, () => new Source( mount, path, null ) is { Shader: "Distortion" or "FakeOmni" } or { Blend: "BLEND_MULTIPLY" } ? path : null ) is not null;

	/// <summary>The path of the main texture of a material, or null.</summary>
	public static string TextureOf( WarframeMount mount, string path )
		=> string.IsNullOrEmpty( path ) ? null : _textures.Get( mount, path, () => new Source( mount, path, null ).TexturePath( "DiffuseMap" ) );

	/// <summary>A layer over a character, or null when the game has no such material. It is shared, so nothing may change it.</summary>
	public static Material Body( WarframeMount mount, string path )
		=> string.IsNullOrEmpty( path ) ? null : _materials.Get( mount, $"{path}?body", () => BuildBody( mount, path ) );

	static Material BuildBody( WarframeMount mount, string path )
	{
		// For what the game gives to a lit surface, such as ice, which only has a colour.
		const float iceCover = 0.55f, iceBrightness = 1.6f;
		var source = new Source( mount, path, null );
		if ( (source.Texture( "DiffuseMap" ) ?? source.Texture( "PrimaryDiffuse" ) ?? source.Texture( "PackMap" )) is not { } first ) return null;
		var second = source.Texture( "SecondaryMap" );
		bool isIce = source.Shader == "EffectsPBRFill";
		var tint = source.Three( "TintColor", 1 );
		// Without colours for dark and bright parts, it is one colour that starts from black.
		var (low, high) = (source.Three( "LowColor", 0 ), source.Three( "HighColor", 0 ));
		if ( high == Vector3.Zero || source.Shader is "CausticsFX" or "StunProjection" ) (low, high) = (Vector3.Zero, tint);
		// Blood keeps the colour of its picture, which one channel can't.
		if ( source["MAPPING"] == "COLOR_MAPPING" ) (low, tint, high) = (Vector3.Zero, new( 0.12f, 0.004f, 0.002f ), new( 0.3f, 0.015f, 0.01f ));
		if ( isIce ) (low, high) = (tint * 0.3f, new( 0.6f, 0.8f, 0.9f ));
		var scale = source.Four( "uvScales", 1, 1, 1, 1 );
		var pan = new Vector4( source.Numbers( "Pan", 0, 0 )[0], source.Numbers( "Pan", 0, 0 )[1], source.Numbers( "PanSecond", 0, 0 )[0], source.Numbers( "PanSecond", 0, 0 )[1] );
		if ( source.Shader == "FireProjection" )
		{
			// These are along the axes of the game, where y goes up.
			var (size, move) = (source.Three( "coordScale", 1 ), source.Three( "diffusePan", 0 ));
			(scale, pan) = (new( size.x, size.y, 1, 1 ), new( move.x, move.y, 0, 0 ));
		}

		var material = Material.Create( $"{mount.Ident}{path}_body", "shaders/warframe_body.shader", true );
		material.Set( "g_tFirst", first );
		material.Set( "g_tSecond", second ?? Texture.White );
		material.Set( "g_bUseSecond", second is not null );
		material.Set( "g_vScale", scale );
		material.Set( "g_vPan", pan );
		material.Set( "g_vLowColor", low );
		material.Set( "g_vTint", tint );
		material.Set( "g_vHighColor", high );
		// The game makes the lines of water light by raising the picture to a power, and then has to make them bright again.
		material.Set( "g_flContrast", source.Shader == "CausticsFX" ? 2f : 1f );
		material.Set( "g_flBrightness", isIce ? iceBrightness : Brightness( source.Number( "UnlitAtten", 1 ) ) );
		material.Set( "g_flCover", isIce ? iceCover : source.Blend == "BLEND_ALPHA" ? 1f : 0f );
		bool isStun = source.Shader == "StunProjection";
		material.Set( "g_nFresnel", isStun ? 2 : source.Is( "FRESNEL_MASK" ) ? source.Is( "INVERT_FRESNEL" ) ? 2 : 1 : 0 );
		material.Set( "g_flFresnelPower", source.Number( isStun ? "Fresnel" : "FresnelPower", 1 ) );
		material.Attributes.Set( "translucent", true );
		return material;
	}

	/// <summary>For parts of a mesh whose material is hidden.</summary>
	public static Material Invisible
	{
		get
		{
			if ( _invisible is not null ) return _invisible;
			_invisible = Material.Create( "warframe_invisible", "shaders/warframe_fx.shader" );
			_invisible.Set( "g_flFade", 0f );
			_invisible.Attributes.Set( "translucent", true );
			return _invisible;
		}
	}

	/// <summary>A material that one effect can change with <see cref="Animate"/>. Give it back with <see cref="Return"/>.</summary>
	public static Material Rent( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes = null )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		return SpareFor( mount, path, changes ).TryPop( out var material ) ? material : Build( mount, path, changes );
	}

	/// <summary>Guns fire many times a second, so the next shot uses the material again.</summary>
	public static void Return( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes, Material material )
	{
		// The game may be unmounted by now.
		if ( mount.Effects is not null ) SpareFor( mount, path, changes ).Push( material );
	}

	static Stack<Material> SpareFor( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes ) => _spare.Get( mount, KeyOf( path, changes ), () => new() );

	/// <summary>Sets a property that changes over the life of an effect. Those that the shader does not have do nothing.</summary>
	public static void Animate( Material material, string property, float value )
	{
		switch ( property )
		{
			case "UnlitAtten":
				material.Set( "g_flBrightness", Brightness( value ) );
				// Would turn black at the end otherwise.
				material.Set( "g_flFade", value.Clamp( 0, 1 ) );
				break;
			case "vScalesFade" or "nScalesFade": material.Set( "g_flVertexFade", value ); break;
			case "BlueClipThreshold": material.Set( "g_flBlueThreshold", value ); break;
			case "ClipThreshold": material.Set( "g_flClipThreshold", value ); break;
			case "SmoothThreshold": material.Set( "g_vSmoothThreshold", new Vector2( value - 1, value ) ); break;
			case "CustomTime": material.Set( "g_flCustomTime", value ); break;
			case "AlphaAtten": material.Set( "g_flAlphaScale", value ); break;
		}
	}

	/// <summary>
	/// The game goes up to hundreds, which its own tone mapping brings down. That would only be white here, so what is brighter
	/// than the screen counts by the number of times it doubles.
	/// </summary>
	public static float Brightness( float value ) => value <= 1 ? Math.Max( value, 0 ) : 1 + MathF.Log2( value ) * 0.8f;

	/// <summary>What a particle needs from a material, for the sprites of the engine. Returns null when it has no texture.</summary>
	public static FxSprite Sprite( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes = null )
		=> string.IsNullOrEmpty( path ) ? null : _sprites.Get( mount, KeyOf( path, changes ), () => BuildSprite( mount, path, changes ) );

	/// <summary>
	/// Where a particle that bends what is behind it moves that to, in red and green around a half. Returns null when it has no texture.
	/// </summary>
	public static Texture Directions( WarframeMount mount, string path )
		=> _directions.Get( mount, path, () => new Source( mount, path, null ).Texture( "DiffuseMap" ) is { } texture ? BuildDirections( texture ) : null );

	/// <summary>
	/// The engine bends all of the square and has no more of the background than what is behind it, so it must not bend near
	/// the edges, or where the texture is clear.
	/// </summary>
	static Texture BuildDirections( Texture source )
	{
		const float border = 0.15f;
		var pixels = source.GetPixels();
		var data = new byte[pixels.Length * 4];
		for ( int i = 0; i < pixels.Length; i++ )
		{
			float x = (i % source.Width + 0.5f) / source.Width, y = (i / source.Width + 0.5f) / source.Height;
			float inside = (MathF.Min( MathF.Min( x, 1 - x ), MathF.Min( y, 1 - y ) ) / border).Clamp( 0, 1 );
			float amount = inside * pixels[i].a / 255f;
			(data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = (Bent( pixels[i].r ), Bent( pixels[i].g ), 255, 255);

			byte Bent( byte value ) => (byte)(127.5f + (value - 127.5f) * amount);
		}
		return Texture.Create( source.Width, source.Height ).WithData( data ).WithMips().Finish();
	}

	static string KeyOf( string path, IReadOnlyDictionary<string, float[]> changes )
		=> changes is null || changes.Count == 0 ? path : $"{path}?{string.Join( '&', changes.Select( x => $"{x.Key}={string.Join( ',', x.Value )}" ) )}";

	/// <summary>The properties of a material with the changes of an effect.</summary>
	sealed class Source
	{
		readonly WarframeMount _mount;
		readonly MaterialData _data;
		readonly IReadOnlyDictionary<string, float[]> _changes;

		/// <summary>The name of the game's shader, which tells what the properties mean. Null when the game has no such material.</summary>
		public string Blend => this["Blend"];
		public string Shader { get; }

		public Source( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes )
		{
			if ( !mount.PackagesBin.Contains( path ) ) return;
			var own = "";
			if ( mount.ModelHeaders.Read( path ) is { Length: > 0 } entry )
			{
				var reader = new AssetReader( entry );
				own = AssetHeader.Read( ref reader ).Attributes;
			}
			_mount = mount;
			_changes = changes;
			_data = new( mount.PackagesBin, path, own );
			Shader = _data["Shader0"]?.Split( '/' )[^1].Replace( ".hlsl", "" );
		}

		public string this[string key] => _data[key];
		public bool Is( string key ) => _data.IsEnabled( key );

		/// <summary>The numbers of a shader property by its name without prefix. Always as many as there are in the fallback.</summary>
		public float[] Numbers( string key, params float[] fallback )
		{
			var numbers = _changes?.GetValueOrDefault( key ) ?? FxData.NumbersOf( new PropertyNode( key, _data["PS:" + key] ?? _data["VS:" + key] ) );
			return numbers.Length >= fallback.Length ? numbers : fallback;
		}

		public float Number( string key, float fallback ) => Numbers( key, fallback )[0];
		public Vector2 Two( string key, float x, float y ) => Numbers( key, x, y ) is var v ? new( v[0], v[1] ) : default;
		public Vector3 Three( string key, float all ) => Numbers( key, all, all, all ) is var v ? new( v[0], v[1], v[2] ) : default;
		public Vector4 Four( string key, float x, float y, float z, float w ) => Numbers( key, x, y, z, w ) is var v ? new( v[0], v[1], v[2], v[3] ) : default;

		/// <summary>Null when the slot is empty, or the game has no such texture.</summary>
		public string TexturePath( string slot ) => _data?.TexturePath( slot ) is { } path && _mount.TextureHeaders.Contains( path ) ? path : null;

		public Texture Texture( string slot ) => TexturePath( slot ) is { } path ? _mount.LoadTexture( path ) : null;

		/// <summary>The colours that dark and bright parts of the picture get.</summary>
		public (Vector3 Low, Vector3 High) Ramp()
		{
			var (low, high) = (Three( "LowColor", 0 ), Three( "HighColor", 1 ));
			// Without colours of its own, the material counts on those of what uses it.
			return low == Vector3.Zero && high == Vector3.Zero ? (low, Vector3.One) : (low, high);
		}
	}

	/// <summary>Textures with one channel only have red.</summary>
	static bool IsSingleChannel( Texture texture ) => texture.ImageFormat is ImageFormat.ATI1N;

	/// <summary>Which channel has the picture. Zero when it has colours of its own.</summary>
	static Vector4 ChannelOf( Texture texture, string choice )
	{
		if ( IsSingleChannel( texture ) ) return new( 1, 0, 0, 0 );
		return choice?.Split( '_' )[^1] switch
		{
			"RED" => new( 1, 0, 0, 0 ),
			"GREEN" => new( 0, 1, 0, 0 ),
			"ALPHA" when HasAlpha( texture ) => new( 0, 0, 0, 1 ),
			_ => default
		};
	}

	/// <summary>
	/// A material that maps colours takes one channel for the colour, and another or the alpha for how much there is.
	/// Without an alpha, the picture is both.
	/// </summary>
	static (Vector4 Picture, bool UsesAlpha) ChannelsOf( Source source, Texture texture, bool isMapped )
	{
		var amount = source.Is( "ONE_COMPONENT" ) ? "RED" : source["SINGLE_CHANNEL"] ?? source["USE_SINGLE_CHANNEL"];
		var channel = ChannelOf( texture, amount );
		bool usesAlpha = HasAlpha( texture ) && (channel == default ? source["Blend"] != "BLEND_ADD" : channel.w > 0);
		if ( isMapped && (channel == default || usesAlpha) ) channel = ChannelOf( texture, source["COLOR_MAP_CHANNEL"] );
		return (channel, usesAlpha);
	}

	/// <summary>Many have room for an alpha and don't use it, also when their material asks for it.</summary>
	static bool HasAlpha( Texture texture )
	{
		if ( texture.ImageFormat is not (ImageFormat.DXT3 or ImageFormat.DXT5 or ImageFormat.BC7 or ImageFormat.BGRA8888) ) return false;
		int mip = 0;
		while ( mip < texture.Mips - 1 && Math.Max( texture.Width, texture.Height ) >> mip > 32 ) mip++;
		return texture.GetPixels( mip ).Any( x => x.a < 250 );
	}

	static Material Build( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes )
	{
		var source = new Source( mount, path, changes );
		if ( source.Shader is null || !_shaders.Contains( source.Shader ) ) return null;
		if ( (source.Texture( "DiffuseMap" ) ?? source.Texture( "DiffuseTex" )) is not { } first ) return null;

		var material = Material.Create( $"{mount.Ident}{path}", "shaders/warframe_fx.shader", true );
		var second = source.Texture( "SecondaryMap" );
		var third = source.Texture( "ThirdMap" );
		var blend = source["Blend"];
		bool doubleSided = source.Is( "DoubleSided" );
		int colorMode = source.Is( "COLOR_MAPPING" ) ? 1 : 0;
		var (low, high) = source.Ramp();
		var tint = source.Three( "TintColor", 1 );
		var firstUv = new Vector4( 1, 1, 0, 0 );
		var secondUv = firstUv;
		var pan = Vector4.Zero;
		Vector4 ripple = default, rippleAmount = default;

		switch ( source.Shader )
		{
			case "CombinerFXFill":
				var scales = source.Four( "uvScales", 1, 1, 1, 1 );
				var offsets = source.Four( "uvOffsets", 0, 0, 0, 0 );
				var (panFirst, panSecond) = (source.Numbers( "Pan", 0, 0 ), source.Numbers( "PanSecond", 0, 0 ));
				firstUv = new( scales.x, scales.y, offsets.x, offsets.y );
				secondUv = new( source.Is( "FLIP_SECOND_TEX" ) ? -scales.z : scales.z, scales.w, offsets.z, offsets.w );
				pan = new( panFirst[0], panFirst[1], panSecond[0], panSecond[1] );
				var panThird = source.Four( "PanScaleThird", 0, 0, 1, 1 );
				material.Set( "g_vPanThird", panThird );
				material.Set( "g_vThirdUv", new Vector4( panThird.z, panThird.w, 0, 0 ) );
				material.Set( "g_vStrengths", new Vector3( source.Number( "Scalar1", 1 ), source.Number( "Scalar2", 1 ), source.Number( "Scalar3", 1 ) ) );
				material.Set( "g_nCombine", second is null ? 0 : source["COMBINER_OP"] switch { "MULTIPLY" => 2, "ADD_TWO_MULTIPLY_ONE" when third is not null => 3, "ADD_THREE" when third is not null => 4, _ => 1 } );
				if ( source.Is( "RIPPLE" ) )
				{
					ripple = source.Four( "RipplePan", 0, 0, 1, 1 );
					var amount = source.Two( "RippleScale", 0, 0 );
					rippleAmount = new( amount.x, amount.y, amount.x, amount.y );
				}
				material.Set( "g_bUseRedMask", source.Is( "RED_VERT_MULTIPLY" ) );
				if ( source["COLOR_SPECIAL"] == "CLIP_BLUE_VERTEX" ) material.Set( "g_flBlueThreshold", source.Number( "BlueClipThreshold", 1 ) );
				if ( source.Is( "FRESNEL_MASK" ) ) material.Set( "g_nFresnel", source.Is( "INVERT_FRESNEL" ) ? 2 : 1 );
				if ( source.Is( "FRESNEL_GRADIENT_MAPPING" ) && source.Texture( "FresnelColorMap" ) is { } gradient )
				{
					material.Set( "g_tFresnelRamp", gradient );
					material.Set( "g_bUseFresnelRamp", true );
					material.Set( "g_vFresnelRampParams", new Vector3( source.Number( "FresnelGradientScale", 1 ), source.Number( "FresnelGradientPan", 0 ), source.Number( "FresnelGradientBaseStrength", 0 ) ) );
				}
				if ( source.Is( "THRESHOLD_CLIP" ) ) material.Set( "g_flClipThreshold", source.Number( "ClipThreshold", 0 ) );
				material.Set( "g_vSmoothThreshold", source.Two( "SmoothThresholdsStartEnd", -1, 0 ) );
				SetVertexEffect();
				// It is either two colours or a tint. The one that is not used often has values too.
				colorMode = source["MAPPING"] == "COLOR_MAPPING" ? 1 : 0;
				if ( colorMode == 1 ) tint = Vector3.One;
				break;

			case "ParticleShading" or "BeamShading" or "ProceduralWeaponTrails" or "GPUParticlesDraw":
				bool trail = source.Shader == "ProceduralWeaponTrails";
				second = source.Is( "SECOND_TEXTURE" ) ? source.Texture( "DiffuseMapTwo" ) : null;
				var secondParams = source.Four( "SecondParams", 0, 0, 1, 1 );
				secondUv = new( secondParams.z, secondParams.w, 0, 0 );
				if ( source.Shader == "BeamShading" )
				{
					firstUv = source.Four( "UvScalePan", 1, 1, 0, 0 );
					pan = new( firstUv.z, firstUv.w, secondParams.x, secondParams.y );
					firstUv = new( firstUv.x, firstUv.y, 0, 0 );
				}
				else
				{
					var scale = source.Two( "uvScale", 1, 1 );
					firstUv = new( scale.x, scale.y, 0, 0 );
					pan = new( 0, 0, secondParams.x, secondParams.y );
				}
				material.Set( "g_nCombine", second is null ? 0 : source.Is( "ADD_SECOND" ) ? 1 : 2 );
				if ( source.Is( "UV_DISTORT" ) )
				{
					ripple = source.Four( "DistortPan", 0, 0, 1, 1 );
					var amount = source.Two( "DistortScale", 0, 0 );
					float share = trail ? 1 : source.Number( "SecondMapDistortScale", 0 );
					rippleAmount = new( amount.x, amount.y, amount.x * share, amount.y * share );
				}
				// Only the pictures of beams and ribbons stand upright.
				material.Set( "g_bLineAlongY", source.Shader == "BeamShading" || source.Is( "ROTATE_UV_NINETY" ) || source["EXTRA_EFFECT"] == "ROTATE_FOR_RIBBON" );
				doubleSided = true;
				tint = Vector3.One;
				if ( source.Is( "ENERGY_COLOR" ) ) colorMode = 1;
				if ( trail )
				{
					colorMode = source.Is( "USE_TEXTURE_COLOR" ) ? 0 : 1;
					if ( colorMode == 0 ) tint = high;
					material.Set( "g_vFrontGlow", source.Two( "FrontGlow", 1.2f, 4 ) );
					if ( source.Is( "FADE_AT_LEAD_IN" ) ) material.Set( "g_flLeadIn", source.Number( "LeadInFadePercentage", 0 ) );
				}
				else if ( source.Is( "COLOR_MAPPING" ) && !source.Is( "CM_USE_PARTICLE_COLOR" ) && source.Texture( "ColorMap" ) is { } ramp )
				{
					colorMode = 2;
					material.Set( "g_tColorRamp", ramp );
					material.Set( "g_flColorRampY", source.Number( "yValue", 0 ) );
				}
				break;

			default:
				var (move, tiles) = (source.Numbers( "Pan", 0, 0 ), source.Two( "uvTiles", 1, 1 ));
				pan = new( move[0], move[1], 0, 0 );
				firstUv = new( tiles.x, tiles.y, 0, 0 );
				second = null;
				if ( source.Is( "FRESNEL_TYPE" ) ) material.Set( "g_nFresnel", source["FRESNEL_TYPE"] == "RIM" ? 2 : 1 );
				break;
		}

		var normal = rippleAmount == Vector4.Zero ? null : source.Texture( "NormalMap" );
		var (picture, usesAlpha) = ChannelsOf( source, first, colorMode > 0 );
		if ( source.Shader == "ProceduralWeaponTrails" ) usesAlpha = source.Is( "USE_TEXTURE_ALPHA" ) && HasAlpha( first );
		// The brightness already counts once.
		if ( !usesAlpha && low == Vector3.Zero ) low = high;
		SetTexture( "First", first, picture );
		SetTexture( "Second", second, second is null ? default : ChannelOf( second, null ) );
		SetTexture( "Third", third, third is null ? default : ChannelOf( third, null ) );
		material.Set( "g_tRipple", normal ?? Texture.White );
		material.Set( "g_vRippleUv", ripple );
		material.Set( "g_vRippleAmount", normal is null ? Vector4.Zero : rippleAmount );
		material.Set( "g_vFirstUv", firstUv );
		material.Set( "g_vSecondUv", secondUv );
		material.Set( "g_vPan", pan );
		material.Set( "g_flTimeScale", source.Number( "TimeScalar", 1 ) );
		material.Set( "g_flCustomTime", source.Number( "CustomTime", 0 ) );
		material.Set( "g_nColorMode", colorMode );
		material.Set( "g_vLowColor", low );
		material.Set( "g_vHighColor", high );
		material.Set( "g_vTint", tint );
		material.Set( "g_flBrightness", Brightness( source.Number( "UnlitAtten", 1 ) ) );
		material.Set( "g_bAlphaFromTexture", usesAlpha );
		material.Set( "g_flAlphaScale", source.Number( "AlphaAtten", 1 ) * source.Number( "AlphaScale", 1 ) );
		material.Set( "g_flCover", blend is "BLEND_ADD" or "BLEND_ALPHA_ADDITIVE" ? 0f : 1f );
		material.Set( "g_flFresnelPower", source.Number( "FresnelPower", 1 ) );
		if ( source.Is( "SOFT_CLIP" ) || source.Is( "SOFTEN_ALPHA" ) || source.Is( "SOFTEN_ALL" ) )
		{
			bool inverted = source.Is( "INVERT_SOFT_CLIP" ) || source.Is( "INVERT_SOFTEN" );
			material.Set( "g_nSoftClip", inverted ? 2 : 1 );
			material.Set( "g_vSoftClipParams", new Vector2( source.Number( "Hardness", 1 ), source.Number( "DepthBias", 0 ) ) );
			if ( source["COLOR_SPECIAL"] == "ADD_INVERTED_SOFT_CLIP" ) material.Set( "g_vSoftClipGlow", source.Two( "AddSoftClipValues", 0, 1 ) );
		}
		if ( source.Is( "DISTANCE_FADE" ) ) material.Set( "g_vDistanceFade", source.Two( "FadeParams", 0, 0 ) );
		material.Set( "g_vEdgeFade", new Vector2( source.Is( "FADEXEDGE" ) ? 1 : 0, source.Is( "FADEYEDGE" ) ? 1 : 0 ) );
		material.SetFeature( "F_RENDER_BACKFACES", doubleSided ? 1 : 0 );
		// A material that is made here does not get this from its shader. Without it, a mesh is drawn before the ground behind it.
		material.Attributes.Set( "translucent", true );
		return material;

		void SetTexture( string name, Texture texture, Vector4 channel )
		{
			material.Set( $"g_t{name}", texture ?? Texture.White );
			material.Set( $"g_v{name}Channel", channel );
		}

		void SetVertexEffect()
		{
			// The axes change places, and one is mirrored, which matters for neither of these.
			Vector3 Axes( string key, float all ) => source.Three( key, all ) is var v ? new( v.z, v.x, v.y ) : default;
			if ( source["VERTEX_EFFECT"] == "SCALE_VERTEX" )
			{
				material.Set( "g_nVertexEffect", 1 );
				material.Set( "g_vVertexFrom", Axes( "vScalesStart", 0 ) );
				material.Set( "g_vVertexTo", Axes( "vScales", 1 ) );
				material.Set( "g_flVertexFade", source.Number( "vScalesFade", 1 ) );
				material.Set( "g_bVertexUseGreen", source.Number( "vScalesUseGreen", 0 ) > 0.5f );
			}
			else if ( source["VERTEX_EFFECT"] == "SCALE_VERTEX_BY_NORMAL" )
			{
				material.Set( "g_nVertexEffect", 2 );
				material.Set( "g_vVertexTo", Axes( "nScales", 0 ) * ModelLoader.InchesPerMeter );
				material.Set( "g_flVertexFade", source.Number( "nScalesFade", 1 ) );
				material.Set( "g_bVertexUseGreen", source.Number( "nScalesUseGreen", 0 ) > 0.5f );
			}
		}
	}

	/// <summary>The game's blood is nearly black, and its lighting makes it red again.</summary>
	const float BloodBrightness = 5, MistBrightness = 1.2f;

	/// <summary>Drops of blood. Their picture has the bumps in its colours and the shape in its alpha.</summary>
	static FxSprite BuildBlood( Source source )
	{
		if ( source.Texture( "BloodMap" ) is not { } texture ) return null;
		var (dark, light) = (source.Three( "BloodDarkColor", 0.03f ) * BloodBrightness, source.Three( "BloodLightColor", 0.004f ) * BloodBrightness);
		// The game raises it while the blood dries up. This is only where it starts.
		float threshold = source.Number( "ErosionThreshold", 0.1f ) * 0.5f, amount = source.Number( "AlphaAtten", 1 );
		var blood = Convert( texture, x =>
		{
			// Bumps that face up catch some light.
			float up = MathF.Pow( x.g, 1 / 2.2f ) * 2 - 1;
			var color = Vector3.Lerp( light, dark, 0.5f + x.a / 2 ) * (1 + up * 0.6f);
			return new Color( color.x, color.y, color.z, ((x.a - threshold) / (1 - threshold) * amount).Clamp( 0, 1 ) );
		} );
		return new( blood, false, Color.White, Math.Max( (int)source.Number( "tileX", 1 ), 1 ), Math.Max( (int)source.Number( "tileY", 1 ), 1 ), !source.Is( "USE_PARTICLE_COLOR" ) );
	}

	static FxSprite BuildSprite( WarframeMount mount, string path, IReadOnlyDictionary<string, float[]> changes )
	{
		var source = new Source( mount, path, changes );
		if ( source.Shader == "BloodSprite" ) return BuildBlood( source );
		var texture = source.Shader is null || !_shaders.Contains( source.Shader ) ? null : source.Texture( "TemperatureAlphaMap" ) ?? source.Texture( "DiffuseMap" ) ?? source.Texture( "DiffuseTex" );
		if ( texture is null ) return null;

		bool additive = source["Blend"] is "BLEND_ADD" or "BLEND_ALPHA_ADDITIVE";
		float brightness = Brightness( source.Number( "UnlitAtten", 1 ) );
		int columns = (int)source.Number( "tileX", source.Number( "TileX", 1 ) ), rows = (int)source.Number( "tileY", source.Number( "TileY", 1 ) );
		var (low, high) = source.Ramp();
		var tint = source.Three( "TintColor", 1 );
		Func<Color, Color> convert = null;
		bool isBlood = false;

		if ( source.Shader == "ExplosionSpriteShading" )
		{
			// Red is how hot it is and green how much there is. Hot parts glow, and the rest is smoke.
			var smoke = source.Three( "SmokeColor", 0.1f );
			isBlood = smoke.x > smoke.y * 4;
			if ( isBlood ) smoke *= MistBrightness;
			float heat = Math.Min( source.Number( "TemperatureAtten", 0 ), 1 );
			const float headroom = 2;
			brightness *= headroom;
			convert = x => Opaque( (smoke + Vector3.Lerp( low, high, x.r ) * x.r * heat * headroom) / headroom, x.g );
		}
		else if ( source.Is( "COLOR_MAPPING" ) && !source.Is( "CM_USE_PARTICLE_COLOR" ) && source.Texture( "ColorMap" ) is { } map )
		{
			var pixels = map.GetPixels();
			int row = (int)(source.Number( "yValue", 0 ).Clamp( 0, 1 ) * (map.Height - 1)) * map.Width;
			var (channel, usesAlpha) = ChannelsOf( source, texture, true );
			convert = x => ValueOf( x, channel ) is var value ? Opaque( LinearOf( pixels[row + (int)(value * (map.Width - 1))] ), usesAlpha ? x.a : value ) : default;
		}
		else
		{
			bool mapped = source.Is( "COLOR_MAPPING" ) || source.Is( "ENERGY_COLOR" );
			var (channel, usesAlpha) = ChannelsOf( source, texture, mapped );
			// Without colours in the picture, they come from the material and the particle.
			if ( !mapped ) (low, high) = (Vector3.One, Vector3.One);
			else if ( !usesAlpha && low == Vector3.Zero ) low = high;
			float largest = Largest( high );
			if ( channel != default || mapped )
			{
				convert = x => ValueOf( x, channel ) is var value ? Opaque( Vector3.Lerp( low / largest, high / largest, value ), usesAlpha ? x.a : value ) : default;
				tint *= largest;
			}
			// A picture on black without alpha would be a dark square.
			else if ( !additive && !HasAlpha( texture ) ) convert = x => Largest( new( x.r, x.g, x.b ) ) is var value ? Opaque( new Vector3( x.r, x.g, x.b ) / value, value ) : default;
		}

		if ( convert is not null ) texture = Convert( texture, convert );
		return new( texture, additive, new Color( tint.x * brightness, tint.y * brightness, tint.z * brightness, (source.Number( "AlphaAtten", 1 ) * source.Number( "AlphaScale", 1 )).Clamp( 0, 1 ) ), Math.Max( columns, 1 ), Math.Max( rows, 1 ), isBlood );

		static float Largest( Vector3 color ) => Math.Max( Math.Max( color.x, color.y ), Math.Max( color.z, 0.001f ) );
		static float ValueOf( Color color, Vector4 channel ) => (channel == default ? Largest( new( color.r, color.g, color.b ) ) : color.r * channel.x + color.g * channel.y + color.b * channel.z + color.a * channel.w).Clamp( 0, 1 );
		static Color Opaque( Vector3 color, float alpha ) => new( color.x, color.y, color.z, alpha );
	}

	static Vector3 LinearOf( Color32 pixel ) => new( SrgbToLinear( pixel.r ), SrgbToLinear( pixel.g ), SrgbToLinear( pixel.b ) );
	static float SrgbToLinear( byte value ) => MathF.Pow( value / 255f, 2.2f );
	static byte LinearToSrgb( float value ) => (byte)(MathF.Pow( value.Clamp( 0, 1 ), 1 / 2.2f ) * 255 + 0.5f);

	/// <summary>Makes a texture that the sprites of the engine can show, which have no other way to pick a channel or a colour.</summary>
	static Texture Convert( Texture source, Func<Color, Color> convert )
	{
		const int largest = 1024;
		int mip = 0;
		while ( mip < source.Mips - 1 && Math.Max( source.Width, source.Height ) >> mip > largest ) mip++;
		var pixels = source.GetPixels( mip );
		var data = new byte[pixels.Length * 4];
		bool single = IsSingleChannel( source );
		// Most pixels are the same as the one before.
		Color32 last = default;
		Color32 result = default;
		for ( int i = 0; i < pixels.Length; i++ )
		{
			if ( i == 0 || !pixels[i].Equals( last ) )
			{
				last = pixels[i];
				var linear = single ? new Vector3( last.r / 255f ) : LinearOf( last );
				var color = convert( new Color( linear.x, linear.y, linear.z, last.a / 255f ) );
				// Some have a colour where nothing is.
				if ( last.a == 0 ) color.a = 0;
				result = new Color32( LinearToSrgb( color.r ), LinearToSrgb( color.g ), LinearToSrgb( color.b ), (byte)(color.a.Clamp( 0, 1 ) * 255 + 0.5f) );
			}
			(data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = (result.r, result.g, result.b, result.a);
		}
		return Texture.Create( Math.Max( source.Width >> mip, 1 ), Math.Max( source.Height >> mip, 1 ) ).WithData( data ).WithMips().Finish();
	}
}

/// <param name="Tint">The colour of the material, with values above 1 for what glows.</param>
/// <param name="Columns">How many pictures the texture has next to each other, and below each other for <paramref name="Rows"/>.</param>
/// <param name="HasOwnColor">Whether the colours of the particles do not count.</param>
internal sealed record FxSprite( Texture Texture, bool Additive, Color Tint, int Columns = 1, int Rows = 1, bool HasOwnColor = false );

/// <summary>Keeps what was made from the game for as long as it is mounted.</summary>
internal sealed class FxCache<TKey, TValue> where TValue : class
{
	readonly Dictionary<TKey, TValue> _values = [];
	/// <summary>Mounting again makes a new one.</summary>
	FxLibrary _library;

	public TValue Get( WarframeMount mount, TKey key, Func<TValue> make )
	{
		if ( _library != mount.Effects )
		{
			_values.Clear();
			_library = mount.Effects;
		}
		if ( !_values.TryGetValue( key, out var value ) ) _values[key] = value = make();
		return value;
	}
}

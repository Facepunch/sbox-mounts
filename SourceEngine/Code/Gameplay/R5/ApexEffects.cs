using System;
using System.Collections.Concurrent;

namespace Source1.R5;

public enum ApexAmmoTheme
{
	Light,    // Warm gold/orange
	Heavy,    // Deep amber/teal
	Energy,   // Electric cyan/lime
	Shotgun,  // Hot fiery red-orange
	Sniper,   // Bright blue-violet
	Arrows,   // Clean golden trail
	Plasma,   // Fiery crimson/orange (L-STAR)
}

/// <summary>
/// Real 3D textured Apex Legends FX powered by sprite textures extracted directly from Apex's <c>efct</c> v38
/// particle banks (rendered as additive/alpha billboard meshes and glowing tracer ribbons — zero Gizmo debug shapes).
/// </summary>
internal static class ApexEffects
{
	private static readonly ConcurrentDictionary<string, Model> _spriteModels = new( StringComparer.OrdinalIgnoreCase );
	private static Texture _starSprite;
	private static Texture _glowSprite;
	private static Texture _sparkSprite;
	private static Texture _fireSprite;
	private static Texture _smokeSprite;
	private static Texture _beamSprite;

	private static ApexAssets Assets => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;

	internal static Color ThemeColor( ApexAmmoTheme theme ) => theme switch
	{
		ApexAmmoTheme.Light => new( 1.0f, 0.74f, 0.30f ),
		ApexAmmoTheme.Heavy => new( 1.0f, 0.60f, 0.20f ),
		ApexAmmoTheme.Energy => new( 0.30f, 0.95f, 1.0f ),
		ApexAmmoTheme.Shotgun => new( 1.0f, 0.42f, 0.14f ),
		ApexAmmoTheme.Sniper => new( 0.55f, 0.72f, 1.0f ),
		ApexAmmoTheme.Arrows => new( 1.0f, 0.92f, 0.55f ),
		ApexAmmoTheme.Plasma => new( 1.0f, 0.22f, 0.10f ),
		_ => new( 1.0f, 0.75f, 0.35f )
	};

	internal static Color ScreenAccent( ApexAmmoTheme theme ) => theme switch
	{
		ApexAmmoTheme.Light => new( 1.0f, 0.68f, 0.22f, 1f ),
		ApexAmmoTheme.Heavy => new( 0.22f, 0.88f, 0.78f, 1f ),
		ApexAmmoTheme.Energy => new( 0.55f, 1.0f, 0.28f, 1f ),
		ApexAmmoTheme.Shotgun => new( 1.0f, 0.28f, 0.20f, 1f ),
		ApexAmmoTheme.Sniper => new( 0.50f, 0.55f, 1.0f, 1f ),
		ApexAmmoTheme.Plasma => new( 1.0f, 0.32f, 0.15f, 1f ),
		_ => new( 0.28f, 0.85f, 1.0f, 1f )
	};

	private static Texture GetEffectTexture( string efctName, string fallbackMat, Func<Texture> proceduralFallback )
	{
		var tex = Assets?.LoadEffectTexture( efctName, fallbackMat );
		return tex is { IsValid: true, IsError: false } ? tex : proceduralFallback();
	}

	/// <summary>Builds a unit additive or premultiplied billboard quad model using a real Apex particle sprite texture.</summary>
	internal static Model GetSpriteModel( string key, Texture tex, bool additive, Vector3 tint, float opacity = 1f, bool crossed = false ) =>
		_spriteModels.GetOrAdd( key, _ =>
		{
			var mat = Material.Create( $"source1/r5/fx/{key}.vmat", "shaders/source1/r5_model.shader", anonymous: false );
			mat.SetFeature( additive ? "F_ADDITIVE" : "F_TRANSLUCENT", 1 );
			mat.SetFeature( "F_DOUBLE_SIDED", 1 );
			mat.Set( "g_bR2Additive", additive );
			mat.Set( "g_flR2Unlit", 1f );
			mat.Set( "g_flUseColorAlpha", 1f );
			mat.Set( "g_tColor", tex );
			mat.Set( "g_tNormal", Texture.White );
			mat.Set( "g_tGloss", Texture.Black );
			mat.Set( "g_tSpecular", Texture.Black );
			mat.Set( "g_tOcclusion", Texture.White );
			mat.Set( "g_tCavity", Texture.White );
			mat.Set( "g_tEmissive", Texture.Black );
			mat.Set( "g_tEmissiveMultiply", Texture.White );
			mat.Set( "g_tUvDistortion", Texture.White );
			mat.Set( "g_tOpacity", Texture.White );
			mat.Set( "g_tBlendMod", Texture.White );
			mat.Set( "g_tDetail", Texture.White );
			mat.Set( "g_tDetail2", Texture.White );
			mat.Set( "g_tDetailNormal", Texture.White );
			mat.Set( "g_tDetailNormal2", Texture.White );
			mat.Set( "g_vR5UvFlags", Vector4.Zero );
			mat.Set( "g_vR5OpFlags", new Vector4( 0f, 0f, 1f, 0f ) );
			mat.Set( "g_vR2AlbedoTint", new Vector4( tint.x, tint.y, tint.z, opacity ) );
			mat.Set( "g_vR2EmissiveTint", Vector4.Zero );

			var verts = new List<Vertex>( crossed ? 12 : 4 );
			var indices = new List<int>( crossed ? 18 : 6 );

			void AddQuad( Vector3 r, Vector3 u, Vector3 n )
			{
				var b = verts.Count;
				verts.Add( new Vertex( -r - u, n, r, new Vector4( 0, 1, 0, 0 ) ) );
				verts.Add( new Vertex(  r - u, n, r, new Vector4( 1, 1, 0, 0 ) ) );
				verts.Add( new Vertex(  r + u, n, r, new Vector4( 1, 0, 0, 0 ) ) );
				verts.Add( new Vertex( -r + u, n, r, new Vector4( 0, 0, 0, 0 ) ) );
				indices.Add( b ); indices.Add( b + 1 ); indices.Add( b + 2 );
				indices.Add( b ); indices.Add( b + 2 ); indices.Add( b + 3 );
			}

			// Primary camera-facing / transverse quad in YZ plane (normal +X)
			AddQuad( Vector3.Left, Vector3.Up, Vector3.Forward );
			if ( crossed )
			{
				// Star-crossed axial muzzle plumes along +X forward
				AddQuad( Vector3.Forward, Vector3.Up, Vector3.Left );
				AddQuad( Vector3.Forward, Vector3.Left, Vector3.Up );
			}

			var mesh = new Mesh( mat );
			mesh.CreateVertexBuffer( verts.Count, verts );
			mesh.CreateIndexBuffer( indices.Count, indices );
			var bounds = new BBox( new Vector3( -1.5f ), new Vector3( 1.5f ) );
			mesh.Bounds = bounds;
			return Model.Builder.WithName( $"source1/r5/fx/{key}.vmdl" ).AddMesh( mesh ).WithViewBounds( bounds ).Create();
		} );

	private static Model GetSpriteModel( string key, string efctName, string fallbackMat, Func<Texture> proceduralFallback, bool crossed = false )
	{
		var tex = GetEffectTexture( efctName, fallbackMat, proceduralFallback );
		return GetSpriteModel( key, tex, additive: true, Vector3.One, 1f, crossed );
	}

	private static Texture StarSprite => _starSprite ??= BuildProceduralSprite( 64, star: true );
	private static Texture GlowSprite => _glowSprite ??= BuildProceduralSprite( 64, star: false );
	private static Texture SparkSprite => _sparkSprite ??= BuildProceduralStreak( 64, 16 );
	private static Texture FireSprite => _fireSprite ??= BuildProceduralFireball( 128 );
	private static Texture SmokeSprite => _smokeSprite ??= BuildProceduralSmoke( 128 );
	private static Texture BeamSprite => _beamSprite ??= BuildProceduralBeam( 64, 64 );

	private static Texture BuildProceduralBeam( int w, int h )
	{
		var data = new byte[w * h * 4];
		for ( var y = 0; y < h; y++ )
		{
			var dy = MathF.Abs( (y + 0.5f) / h * 2f - 1f );
			// Hot bright core across the beam width with smooth zero-edge falloff.
			var core = MathF.Pow( Math.Clamp( 1f - dy, 0f, 1f ), 1.65f );
			var hot = MathF.Pow( Math.Clamp( 1f - dy * 2.1f, 0f, 1f ), 2.2f );
			var edge = Math.Clamp( (1f - dy) * 3.5f, 0f, 1f );
			for ( var x = 0; x < w; x++ )
			{
				var u = (x + 0.5f) / w;
				var endFade = Math.Clamp( u * 18f, 0f, 1f ) * Math.Clamp( (1f - u) * 14f, 0f, 1f );
				var lum = Math.Clamp( (core * 0.85f + hot * 0.65f) * edge * endFade, 0f, 1f );
				var v = (byte)Math.Clamp( (int)(lum * 255f), 0, 255 );
				var i = (y * w + x) * 4;
				data[i] = v; data[i + 1] = v; data[i + 2] = v; data[i + 3] = v;
			}
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA8888 ).WithSize( w, h ).WithData( data ).WithStaticUsage().Finish();
	}

	/// <summary>Builds a unit crossed axial beam model along +X from x=0 to x=1 (radius +/-0.5 in Y/Z).</summary>
	internal static Model GetAxialBeamModel( string key = "axial_beam" ) =>
		_spriteModels.GetOrAdd( key, _ =>
		{
			var mat = Material.Create( $"source1/r5/fx/{key}.vmat", "shaders/source1/r5_model.shader", anonymous: false );
			mat.SetFeature( "F_ADDITIVE", 1 );
			mat.SetFeature( "F_DOUBLE_SIDED", 1 );
			mat.Set( "g_bR2Additive", true );
			mat.Set( "g_flR2Unlit", 1f );
			mat.Set( "g_flUseColorAlpha", 1f );
			mat.Set( "g_tColor", BeamSprite );
			mat.Set( "g_tNormal", Texture.White );
			mat.Set( "g_tGloss", Texture.Black );
			mat.Set( "g_tSpecular", Texture.Black );
			mat.Set( "g_tOcclusion", Texture.White );
			mat.Set( "g_tCavity", Texture.White );
			mat.Set( "g_tEmissive", Texture.Black );
			mat.Set( "g_tEmissiveMultiply", Texture.White );
			mat.Set( "g_tUvDistortion", Texture.White );
			mat.Set( "g_tOpacity", Texture.White );
			mat.Set( "g_tBlendMod", Texture.White );
			mat.Set( "g_tDetail", Texture.White );
			mat.Set( "g_tDetail2", Texture.White );
			mat.Set( "g_tDetailNormal", Texture.White );
			mat.Set( "g_tDetailNormal2", Texture.White );
			mat.Set( "g_vR5UvFlags", Vector4.Zero );
			mat.Set( "g_vR5OpFlags", new Vector4( 0f, 0f, 1f, 0f ) );
			mat.Set( "g_vR2AlbedoTint", Vector4.One );
			mat.Set( "g_vR2EmissiveTint", Vector4.Zero );

			var verts = new List<Vertex>( 12 );
			var indices = new List<int>( 18 );
			void AddRibbon( Vector3 halfAxis, Vector3 normal )
			{
				var b = verts.Count;
				verts.Add( new Vertex( -halfAxis, normal, Vector3.Forward, new Vector4( 0, 1, 0, 0 ) ) );
				verts.Add( new Vertex( Vector3.Forward - halfAxis, normal, Vector3.Forward, new Vector4( 1, 1, 0, 0 ) ) );
				verts.Add( new Vertex( Vector3.Forward + halfAxis, normal, Vector3.Forward, new Vector4( 1, 0, 0, 0 ) ) );
				verts.Add( new Vertex( halfAxis, normal, Vector3.Forward, new Vector4( 0, 0, 0, 0 ) ) );
				indices.Add( b ); indices.Add( b + 1 ); indices.Add( b + 2 );
				indices.Add( b ); indices.Add( b + 2 ); indices.Add( b + 3 );
			}
			// 3 crossed axial planes at 0/60/120 deg so the beam looks cylindrical from every viewing angle!
			AddRibbon( new Vector3( 0, 0.5f, 0 ), Vector3.Up );
			AddRibbon( new Vector3( 0, 0.25f, 0.433f ), new Vector3( 0, -0.866f, 0.5f ) );
			AddRibbon( new Vector3( 0, -0.25f, 0.433f ), new Vector3( 0, 0.866f, 0.5f ) );

			var mesh = new Mesh( mat );
			mesh.CreateVertexBuffer( verts.Count, verts );
			mesh.CreateIndexBuffer( indices.Count, indices );
			var bounds = new BBox( new Vector3( -0.1f, -0.6f, -0.6f ), new Vector3( 1.1f, 0.6f, 0.6f ) );
			mesh.Bounds = bounds;
			return Model.Builder.WithName( $"source1/r5/fx/{key}.vmdl" ).AddMesh( mesh ).WithViewBounds( bounds ).Create();
		} );

	/// <summary>Creates a persistent dual-layer additive energy beam updated live via <see cref="ApexLiveBeam.SetEndpoints"/>.</summary>
	internal static ApexLiveBeam CreateLiveBeam( Scene scene, string name, Color outerColor, Color coreColor, bool firstPerson )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return null;
		var go = new GameObject( scene, true, name );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var beam = go.AddComponent<ApexLiveBeam>();
		beam.Setup( outerColor, coreColor, firstPerson );
		return beam;
	}

	/// <summary>Spawns the iconic Charge Rifle high-energy orange-gold railgun beam + blinding white core + scorch flash.</summary>
	internal static void SpawnChargeRifleBeam( Scene scene, Vector3 start, Vector3 end, bool isFullBlast = true )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return;
		var dist = start.Distance( end );
		if ( dist < 8f ) return;

		var go = new GameObject( scene, true, "r5_charge_rifle_beam" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = start;
		var fx = go.AddComponent<ApexTimedBeam>();
		fx.Start = start;
		fx.End = end;
		fx.OuterColor = new Color( 1.0f, 0.42f, 0.06f );
		fx.CoreColor = new Color( 1.0f, 0.98f, 0.88f );
		fx.OuterWidth = isFullBlast ? 26f : 7f;
		fx.CoreWidth = isFullBlast ? 9.5f : 2.6f;
		fx.Duration = isFullBlast ? 0.42f : 0.10f;

		if ( isFullBlast )
			SpawnExplosion( scene, end, new Color( 1.0f, 0.55f, 0.12f ), 180f, 0.36f );
	}

	internal static Texture FallbackBeamSprite => BeamSprite;
	internal static Texture FallbackFireSprite => FireSprite;
	internal static Texture FallbackSmokeSprite => SmokeSprite;

	private static float Hash2D( int x, int y )
	{
		var n = x * 374761393 + y * 668265263;
		n = (n ^ (n >> 13)) * 1274126177;
		return ((n ^ (n >> 16)) & 0x7FFFFFFF) / (float)0x7FFFFFFF;
	}

	private static float ValueNoise2D( float x, float y )
	{
		var ix = (int)MathF.Floor( x );
		var iy = (int)MathF.Floor( y );
		var fx = x - ix;
		var fy = y - iy;
		fx = fx * fx * (3f - 2f * fx);
		fy = fy * fy * (3f - 2f * fy);
		var a = Hash2D( ix, iy );
		var b = Hash2D( ix + 1, iy );
		var c = Hash2D( ix, iy + 1 );
		var d = Hash2D( ix + 1, iy + 1 );
		return MathX.Lerp( MathX.Lerp( a, b, fx ), MathX.Lerp( c, d, fx ), fy );
	}

	private static float Fbm2D( float x, float y )
	{
		var sum = 0f;
		var amp = 0.5f;
		for ( var i = 0; i < 4; i++ )
		{
			sum += ValueNoise2D( x, y ) * amp;
			x *= 2.03f;
			y *= 2.03f;
			amp *= 0.5f;
		}
		return sum;
	}

	private static Texture BuildProceduralFireball( int size )
	{
		var data = new byte[size * size * 4];
		var half = size * 0.5f;
		for ( var y = 0; y < size; y++ )
		{
			for ( var x = 0; x < size; x++ )
			{
				var dx = (x + 0.5f - half) / half;
				var dy = (y + 0.5f - half) / half;
				var r = MathF.Sqrt( dx * dx + dy * dy );
				var n = Fbm2D( dx * 3.4f + 7.1f, dy * 3.4f + 2.3f );
				var n2 = Fbm2D( dx * 7.2f + 1.9f, dy * 7.2f + 11.4f );
				var radial = Math.Clamp( 1f - r * (1.02f + (n - 0.5f) * 0.55f), 0f, 1f );
				var flame = MathF.Pow( radial, 1.35f ) * (0.55f + 0.75f * n2);
				// Soft circular outer fade to absolute zero so billboard edges are 100% invisible.
				var edgeFade = Math.Clamp( (0.98f - r) * 3.2f, 0f, 1f );
				var intensity = Math.Clamp( flame * edgeFade * 1.45f, 0f, 1f );
				var core = MathF.Pow( Math.Clamp( radial * edgeFade, 0f, 1f ), 2.2f );
				var cr = Math.Clamp( intensity * 1.15f + core * 0.5f, 0f, 1f );
				var cg = Math.Clamp( MathF.Pow( intensity, 1.35f ) * 0.78f + core * 0.65f, 0f, 1f );
				var cb = Math.Clamp( MathF.Pow( intensity, 2.6f ) * 0.35f + core * 0.35f, 0f, 1f );
				var i = (y * size + x) * 4;
				data[i] = (byte)(cr * 255f);
				data[i + 1] = (byte)(cg * 255f);
				data[i + 2] = (byte)(cb * 255f);
				data[i + 3] = (byte)(intensity * 255f);
			}
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA8888 ).WithSize( size, size ).WithData( data ).WithStaticUsage().Finish();
	}

	private static Texture BuildProceduralSmoke( int size )
	{
		var data = new byte[size * size * 4];
		var half = size * 0.5f;
		for ( var y = 0; y < size; y++ )
		{
			for ( var x = 0; x < size; x++ )
			{
				var dx = (x + 0.5f - half) / half;
				var dy = (y + 0.5f - half) / half;
				var r = MathF.Sqrt( dx * dx + dy * dy );
				var n = Fbm2D( dx * 2.8f + 4.3f, dy * 2.8f + 8.7f );
				var edge = Math.Clamp( 1f - r, 0f, 1f );
				var a = Math.Clamp( edge * edge * (0.35f + 0.9f * n), 0f, 1f );
				var shade = (byte)Math.Clamp( (int)((0.55f + 0.35f * n) * 255f), 0, 255 );
				var i = (y * size + x) * 4;
				data[i] = shade;
				data[i + 1] = shade;
				data[i + 2] = shade;
				data[i + 3] = (byte)(a * 255f);
			}
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA8888 ).WithSize( size, size ).WithData( data ).WithStaticUsage().Finish();
	}

	private static Texture BuildProceduralSprite( int size, bool star )
	{
		var data = new byte[size * size * 4];
		var half = size * 0.5f;
		for ( var y = 0; y < size; y++ )
		{
			for ( var x = 0; x < size; x++ )
			{
				var dx = (x + 0.5f - half) / half;
				var dy = (y + 0.5f - half) / half;
				var r = MathF.Sqrt( dx * dx + dy * dy );
				var core = MathF.Pow( Math.Clamp( 1f - r, 0f, 1f ), 2.2f );
				var intensity = core;
				if ( star )
				{
					var spikes = MathF.Exp( -MathF.Abs( dx ) * 10f ) * Math.Clamp( 1f - MathF.Abs( dy ), 0f, 1f )
						+ MathF.Exp( -MathF.Abs( dy ) * 10f ) * Math.Clamp( 1f - MathF.Abs( dx ), 0f, 1f );
					intensity = Math.Clamp( core * 1.15f + spikes * 0.65f, 0f, 1f );
				}
				var v = (byte)Math.Clamp( (int)(intensity * 255f), 0, 255 );
				var i = (y * size + x) * 4;
				data[i] = v; data[i + 1] = v; data[i + 2] = v; data[i + 3] = v;
			}
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA8888 ).WithSize( size, size ).WithData( data ).WithStaticUsage().Finish();
	}

	private static Texture BuildProceduralStreak( int w, int h )
	{
		var data = new byte[w * h * 4];
		for ( var y = 0; y < h; y++ )
		{
			var dy = MathF.Abs( (y + 0.5f) / h * 2f - 1f );
			var row = MathF.Pow( Math.Clamp( 1f - dy, 0f, 1f ), 1.8f );
			for ( var x = 0; x < w; x++ )
			{
				var u = (x + 0.5f) / w;
				var fade = MathF.Pow( u, 0.6f ) * Math.Clamp( (1f - u) * 8f, 0f, 1f );
				var v = (byte)Math.Clamp( (int)(row * fade * 255f), 0, 255 );
				var i = (y * w + x) * 4;
				data[i] = v; data[i + 1] = v; data[i + 2] = v; data[i + 3] = v;
			}
		}
		return new Texture2DBuilder().WithFormat( ImageFormat.RGBA8888 ).WithSize( w, h ).WithData( data ).WithStaticUsage().Finish();
	}

	/// <summary>Spawns a real textured Apex muzzle flash (crossed 3D RPak sprite plumes + dynamic muzzle light).</summary>
	internal static bool SpawnMuzzleFlash( GameObject attachment, bool firstPerson, float scale = 1f, ApexAmmoTheme theme = ApexAmmoTheme.Light )
	{
		if ( Application.IsDedicatedServer || !attachment.IsValid() || attachment.Scene is not { } scene )
			return true;

		var color = ThemeColor( theme );
		var efctName = theme switch
		{
			ApexAmmoTheme.Shotgun => "wpn_muzzleflash_shotgun",
			ApexAmmoTheme.Energy or ApexAmmoTheme.Plasma => "wpn_muzzleflash_energy",
			ApexAmmoTheme.Sniper => "wpn_muzzleflash_sniper",
			ApexAmmoTheme.Light => "wpn_muzzleflash_smg",
			_ => "wpn_muzzleflash_pistol",
		};

		var go = new GameObject( scene, true, "r5_muzzle_flash" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldTransform = attachment.WorldTransform;

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = GetSpriteModel( $"muzzle_{theme}", efctName, "particle/muzzleflash/muzzleflash", () => StarSprite, crossed: true );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.Tint = color;
		if ( firstPerson )
		{
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
		}

		var light = go.AddComponent<PointLight>();
		light.LightColor = color * 3.0f;
		light.Radius = firstPerson ? 150f : 240f * scale;
		light.Shadows = false;

		var fx = go.AddComponent<FlashLifetime>();
		fx.Anchor = attachment;
		fx.Renderer = renderer;
		fx.Light = light;
		fx.BaseColor = color;
		fx.BaseScale = (firstPerson ? 6.5f : 13.5f) * scale;
		fx.Duration = 0.085f;
		fx.SpinRoll = Random.Shared.Float( 0f, 360f );
		return true;
	}

	/// <summary>Infers an authentic Apex particle color from an <c>efct</c> asset name.</summary>
	internal static Color InferEffectColor( string effectName )
	{
		if ( string.IsNullOrEmpty( effectName ) )
			return new Color( 0.45f, 0.85f, 1.0f );
		var n = effectName.ToLowerInvariant();
		if ( n.Contains( "octane" ) || n.Contains( "stim" ) || n.Contains( "needle" ) || n.Contains( "caustic" ) || n.Contains( "gas" ) || n.Contains( "crypto" ) )
			return new Color( 0.25f, 1.0f, 0.35f );
		if ( n.Contains( "wraith" ) || n.Contains( "void" ) || n.Contains( "portal" ) || n.Contains( "kunai" ) || n.Contains( "phase" ) )
			return new Color( 0.48f, 0.38f, 1.0f );
		if ( n.Contains( "wattson" ) || n.Contains( "elec" ) || n.Contains( "arc" ) || n.Contains( "shock" ) || n.Contains( "lifeline" ) || n.Contains( "energy" ) )
			return new Color( 0.25f, 0.85f, 1.0f );
		if ( n.Contains( "fire" ) || n.Contains( "flame" ) || n.Contains( "thermite" ) || n.Contains( "bloodhound" ) || n.Contains( "valk" ) || n.Contains( "rev" ) || n.Contains( "fuse" ) )
			return new Color( 1.0f, 0.40f, 0.12f );
		if ( n.Contains( "mirage" ) || n.Contains( "holo" ) || n.Contains( "gold" ) || n.Contains( "loba" ) )
			return new Color( 1.0f, 0.78f, 0.28f );
		return new Color( 0.55f, 0.85f, 1.0f );
	}

	/// <summary>
	/// Attaches an active multi-layer <c>efct</c> v38 Apex particle emitter to a viewmodel or world attachment
	/// (driven by <c>AE_CL_CREATE_PARTICLE_EFFECT</c> / <c>AE_CL_STOP_PARTICLE_EFFECT</c>).
	/// </summary>
	internal static GameObject AttachAnimatedEffect( string effectName, GameObject anchor, bool firstPerson, GameObject spaceRoot = null, bool followAnchor = true )
	{
		if ( Application.IsDedicatedServer || !anchor.IsValid() || anchor.Scene is not { } scene )
			return null;

		var go = new GameObject( scene, true, $"r5_fx_{effectName}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		if ( !followAnchor && firstPerson && spaceRoot.IsValid() )
			go.Parent = spaceRoot;
		go.WorldTransform = anchor.WorldTransform;

		var assets = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
		if ( assets?.HasEffect( effectName ) == true )
		{
			var vfx = go.AddComponent<ApexVfxPlayer>();
			vfx.EffectName = effectName;
			vfx.Anchor = followAnchor ? anchor : null;
			vfx.SpaceRoot = followAnchor && firstPerson && spaceRoot.IsValid() ? spaceRoot : null;
			vfx.FirstPerson = firstPerson;
			vfx.IsWorldMapEffect = false;
			vfx.Loop = false;
			vfx.WarmupSeconds = 0f;
			vfx.Scale = 1f;
			vfx.MaxDuration = 16f;
			return go;
		}

		var emitter = go.AddComponent<ApexParticleEmitter>();
		emitter.EffectName = effectName;
		emitter.Anchor = followAnchor ? anchor : null;
		emitter.FirstPerson = firstPerson;
		emitter.IsWorldMapEffect = false;
		emitter.ScaleMultiplier = firstPerson ? 0.14f : 0.45f;
		emitter.MaxDuration = 6f;
		return go;
	}

	internal static Texture FallbackGlowSprite => GlowSprite;
	internal static Texture FallbackSparkSprite => SparkSprite;

	/// <summary>Spawns a fast glowing textured Apex tracer ribbon from <paramref name="start"/> to <paramref name="end"/>.</summary>
	internal static void SpawnTracer( Scene scene, Vector3 start, Vector3 end, ApexAmmoTheme theme )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() )
			return;
		var dist = start.Distance( end );
		if ( dist < 24f )
			return;

		var color = ThemeColor( theme );
		var go = new GameObject( scene, true, "r5_tracer" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = start;

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = GetSpriteModel( $"tracer_{theme}", "wpn_tracer", "particle/tracer", () => SparkSprite, crossed: true );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.Tint = Color.Lerp( color, Color.White, 0.35f );

		var tracer = go.AddComponent<TracerStreak>();
		tracer.Renderer = renderer;
		tracer.Start = start;
		tracer.End = end;
		tracer.Speed = theme == ApexAmmoTheme.Plasma ? 3400f : theme == ApexAmmoTheme.Arrows ? 4400f : 10500f;
		tracer.Length = theme == ApexAmmoTheme.Plasma ? 55f : 95f;
		tracer.Width = theme == ApexAmmoTheme.Plasma ? 3.2f : theme == ApexAmmoTheme.Energy ? 1.8f : 1.1f;
	}

	/// <summary>Spawns a textured Apex impact flash &amp; spark burst at a bullet hit point.</summary>
	internal static void SpawnImpact( Scene scene, Vector3 pos, Vector3 normal, ApexAmmoTheme theme, bool isFlesh = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() )
			return;

		var color = isFlesh ? new Color( 0.95f, 0.18f, 0.14f ) : ThemeColor( theme );
		var efctName = isFlesh ? "P_impact_flesh" : "P_impact_metal_inc";
		var go = new GameObject( scene, true, "r5_impact" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = pos + normal * 2f;

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = GetSpriteModel( $"impact_{efctName}", efctName, "particle/sparks/spark", () => StarSprite, crossed: true );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.Tint = color;

		var light = go.AddComponent<PointLight>();
		light.LightColor = color * 2.0f;
		light.Radius = theme is ApexAmmoTheme.Energy or ApexAmmoTheme.Plasma ? 95f : 60f;
		light.Shadows = false;

		var burst = go.AddComponent<ImpactBurst>();
		burst.Renderer = renderer;
		burst.Normal = normal;
		burst.Color = color;
		burst.Light = light;
		burst.Duration = 0.16f;
		burst.MaxScale = isFlesh ? 9f : 11f;
	}

	/// <summary>Spawns a textured Apex explosion fireball, shockwave flash, and dynamic light.</summary>
	internal static void SpawnExplosion( Scene scene, Vector3 pos, Color color, float radius = 260f, float duration = 0.45f )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() )
			return;

		var go = new GameObject( scene, true, "r5_explosion" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = pos;

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = GetSpriteModel( "exp_fireball", "P_impact_exp_frag_air", "particle/fire/fire", () => GlowSprite, crossed: true );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.Tint = color;

		var light = go.AddComponent<PointLight>();
		light.LightColor = color * 9f;
		light.Radius = radius * 2.2f;
		light.Shadows = false;

		var blast = go.AddComponent<ExplosionBurst>();
		blast.Renderer = renderer;
		blast.Color = color;
		blast.Light = light;
		blast.MaxRadius = radius * 0.42f;
		blast.Duration = duration;
	}

	/// <summary>Spawns a textured additive flame sprite for Thermite fire lines.</summary>
	internal static Model GetFlameSpriteModel() =>
		GetSpriteModel( "thermite_flame", "P_grenade_thermite", "particle/fire/fire", () => FireSprite, crossed: true );

	/// <summary>Spawns a volumetric smoke plume (used by Bangalore Smoke Launcher, explosions, and map vents).</summary>
	internal static void SpawnSmokeCloud( Scene scene, Vector3 center, Color tint, float radius = 210f, float duration = 11f, int puffs = 10 )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return;
		var model = GetSpriteModel( "apex_smoke_puff", SmokeSprite, additive: false, Vector3.One, 0.78f, crossed: false );
		for ( var i = 0; i < puffs; i++ )
		{
			var ang = i * (MathF.Tau / puffs) + Random.Shared.Float( -0.25f, 0.25f );
			var dist = Random.Shared.Float( radius * 0.12f, radius * 0.62f );
			var off = new Vector3( MathF.Cos( ang ) * dist, MathF.Sin( ang ) * dist, Random.Shared.Float( 24f, radius * 0.45f ) );
			var go = new GameObject( scene, true, "r5_smoke_puff" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.WorldPosition = center + off;
			var mr = go.AddComponent<ModelRenderer>();
			mr.Model = model;
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;
			mr.Tint = tint;
			var puff = go.AddComponent<SmokePuff>();
			puff.Renderer = mr;
			puff.BaseTint = tint;
			puff.MaxSize = radius * Random.Shared.Float( 0.55f, 0.95f );
			puff.Duration = duration * Random.Shared.Float( 0.85f, 1.12f );
			puff.Drift = new Vector3( Random.Shared.Float( -12f, 12f ), Random.Shared.Float( -12f, 12f ), Random.Shared.Float( 6f, 18f ) );
		}
	}

	/// <summary>Spawns a 1:1 Apex shield crack electric shatter burst colored by Evo Shield rarity.</summary>
	internal static void SpawnShieldCrack( Scene scene, Vector3 pos, Color shieldColor )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return;
		SpawnExplosion( scene, pos, shieldColor, 95f, 0.32f );
		for ( var i = 0; i < 6; i++ )
		{
			var dir = Vector3.Random.Normal;
			SpawnTracer( scene, pos, pos + dir * Random.Shared.Float( 45f, 95f ), ApexAmmoTheme.Energy );
		}
	}

	[Hide]
	private sealed class SmokePuff : Component
	{
		public ModelRenderer Renderer;
		public Color BaseTint;
		public float MaxSize = 140f;
		public float Duration = 10f;
		public Vector3 Drift;
		private TimeSince _age = 0;
		private float _roll;

		protected override void OnStart() => _roll = Random.Shared.Float( 0f, 360f );

		protected override void OnUpdate()
		{
			if ( _age >= Duration ) { GameObject.Destroy(); return; }
			var frac = _age / Duration;
			var expand = Math.Clamp( frac * 4.5f, 0.25f, 1f );
			var fade = frac > 0.72f ? Math.Clamp( (1f - frac) / 0.28f, 0f, 1f ) : Math.Clamp( frac * 6f, 0f, 1f );
			WorldPosition += Drift * Time.Delta;
			WorldScale = new Vector3( MaxSize * expand );
			if ( Scene?.Camera is { IsValid: true } cam )
			{
				var toCam = (cam.WorldPosition - WorldPosition).Normal;
				if ( toCam.LengthSquared > 1e-4f )
					WorldRotation = Rotation.LookAt( toCam ) * Rotation.FromRoll( _roll + _age * 10f );
			}
			if ( Renderer.IsValid() )
				Renderer.Tint = BaseTint.WithAlpha( BaseTint.a * fade );
		}
	}

	[Hide]
	private sealed class FlashLifetime : Component
	{
		public GameObject Anchor;
		public ModelRenderer Renderer;
		public PointLight Light;
		public Color BaseColor;
		public float BaseScale = 6f;
		public float Duration = 0.055f;
		public float SpinRoll;
		private TimeSince _age = 0;

		protected override void OnUpdate()
		{
			if ( _age >= Duration )
			{
				GameObject.Destroy();
				return;
			}
			if ( Anchor.IsValid() )
				WorldTransform = Anchor.WorldTransform;
			WorldRotation *= Rotation.FromRoll( SpinRoll );

			var t = 1f - Math.Clamp( _age / Duration, 0f, 1f );
			var s = BaseScale * (0.45f + 0.75f * t);
			WorldScale = new Vector3( s * 1.4f, s, s );
			if ( Renderer.IsValid() )
				Renderer.Tint = Color.Lerp( BaseColor, Color.White, 0.45f * t ).WithAlpha( t );
			if ( Light.IsValid() )
				Light.LightColor = BaseColor * (3.0f * t * t);
		}

		protected override void OnPreRender()
		{
			if ( Anchor.IsValid() )
			{
				WorldPosition = Anchor.WorldPosition;
				WorldRotation = Anchor.WorldRotation * Rotation.FromRoll( SpinRoll );
			}
		}
	}

	[Hide]
	private sealed class TracerStreak : Component
	{
		public ModelRenderer Renderer;
		public Vector3 Start;
		public Vector3 End;
		public float Speed = 10000f;
		public float Length = 95f;
		public float Width = 1.2f;
		private float _dist;
		private float _traveled;
		private Vector3 _dir;
		private Rotation _rot;

		protected override void OnStart()
		{
			var delta = End - Start;
			_dist = delta.Length;
			_dir = _dist > 0.001f ? delta / _dist : Vector3.Forward;
			_rot = Rotation.LookAt( _dir );
			WorldRotation = _rot;
		}

		protected override void OnUpdate()
		{
			_traveled += Speed * Time.Delta;
			if ( _traveled - Length >= _dist || _dist <= 1f )
			{
				GameObject.Destroy();
				return;
			}

			var head = Math.Min( _traveled, _dist );
			var tail = Math.Max( 0f, _traveled - Length );
			var segLen = MathF.Max( 1f, head - tail );
			WorldPosition = Start + _dir * ((head + tail) * 0.5f);
			WorldRotation = _rot;
			WorldScale = new Vector3( segLen * 0.5f, Width, Width );
		}
	}

	[Hide]
	private sealed class ImpactBurst : Component
	{
		public ModelRenderer Renderer;
		public Vector3 Normal;
		public Color Color;
		public PointLight Light;
		public float Duration = 0.16f;
		public float MaxScale = 10f;
		private TimeSince _age = 0;

		protected override void OnStart()
		{
			WorldRotation = Rotation.LookAt( Normal ) * Rotation.FromRoll( Random.Shared.Float( 0f, 360f ) );
		}

		protected override void OnUpdate()
		{
			if ( _age >= Duration )
			{
				GameObject.Destroy();
				return;
			}
			var frac = Math.Clamp( _age / Duration, 0f, 1f );
			var inv = 1f - frac;
			var s = MathX.Lerp( MaxScale * 0.35f, MaxScale, MathF.Sqrt( frac ) );
			WorldScale = new Vector3( s * 1.2f, s, s );
			if ( Renderer.IsValid() )
				Renderer.Tint = Color.Lerp( Color, Color.White, 0.4f * inv ).WithAlpha( inv );
			if ( Light.IsValid() )
				Light.LightColor = Color * (2.0f * inv * inv);
		}
	}

	[Hide]
	private sealed class ExplosionBurst : Component
	{
		public ModelRenderer Renderer;
		public Color Color;
		public PointLight Light;
		public float MaxRadius = 90f;
		public float Duration = 0.45f;
		private TimeSince _age = 0;

		protected override void OnUpdate()
		{
			if ( _age >= Duration )
			{
				GameObject.Destroy();
				return;
			}
			var frac = Math.Clamp( _age / Duration, 0f, 1f );
			var inv = 1f - frac;
			var r = MaxRadius * (0.25f + 0.95f * MathF.Sqrt( frac ));
			WorldScale = new Vector3( r );
			WorldRotation *= Rotation.From( Time.Delta * 45f, Time.Delta * 60f, Time.Delta * 30f );
			if ( Renderer.IsValid() )
				Renderer.Tint = Color.Lerp( Color, Color.White, 0.5f * inv * inv ).WithAlpha( inv );
			if ( Light.IsValid() )
				Light.LightColor = Color * (9f * inv * inv);
		}
	}
}

/// <summary>
/// Multi-layer camera-facing billboard particle emitter driven by real Apex Legends <c>efct</c> v38 definitions
/// (real RPak sprite sheets, additive vs premultiplied smoke blending, child emitters, fire/smoke/spark physics,
/// and dynamic fire/flare lights). Used by both map <c>info_particle_system</c> entities and weapon FX.
/// </summary>
public sealed class ApexParticleEmitter : Component
{
	[Property] public string EffectName { get; set; } = "";
	[Property] public bool IsWorldMapEffect { get; set; }
	[Property] public bool FirstPerson { get; set; }
	public GameObject Anchor { get; set; }
	[Property] public float ScaleMultiplier { get; set; } = 1f;
	[Property] public float MaxDuration { get; set; } = 0f;

	private sealed class ParticleSlot
	{
		public GameObject Go;
		public ModelRenderer Renderer;
		public float Phase;
		public float Lifetime;
		public float BaseSize;
		public float SpinSpeed;
		public float SpinOffset;
		public Vector3 Velocity;
		public Vector3 SpawnOffset;
		public Color BaseColor;
		public bool IsSmoke;
		public bool IsFire;
		public bool IsSpark;
		public bool IsLight;
	}

	private readonly List<ParticleSlot> _slots = [];
	private PointLight _light;
	private Color _lightBaseColor;
	private float _lightBaseIntensity;
	private TimeSince _age;
	private bool _initialized;
	private bool _sleepingFar;
	private float _nextFarCheck;

	private static ApexAssets Assets => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;

	protected override void OnStart()
	{
		_age = 0;
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( EffectName ) )
			return;
		if ( Assets?.HasEffect( EffectName ) == true )
		{
			var vfx = GameObject.AddComponent<ApexVfxPlayer>();
			vfx.EffectName = EffectName;
			vfx.Scale = FirstPerson ? 1f : ScaleMultiplier;
			vfx.MaxDuration = MaxDuration;
			vfx.IsWorldMapEffect = IsWorldMapEffect;
			vfx.FirstPerson = FirstPerson;
			vfx.Loop = !FirstPerson && MaxDuration <= 0f;
			vfx.Anchor = Anchor;
			Enabled = false;
			return;
		}
		if ( !IsWorldMapEffect ) BuildSlots();
	}

	private void BuildSlots()
	{
		if ( _initialized )
			return;
		_initialized = true;

		var layers = Assets?.LoadEffectDefinition( EffectName ) ?? [];
		var fallbackColor = ApexEffects.InferEffectColor( EffectName );
		var lowerName = EffectName.ToLowerInvariant();
		var isNameFire = lowerName.Contains( "fire" ) || lowerName.Contains( "flame" ) || lowerName.Contains( "nozzle" ) || lowerName.Contains( "lava" ) || lowerName.Contains( "burn" );
		var isNameSmoke = lowerName.Contains( "smoke" ) || lowerName.Contains( "smk" ) || lowerName.Contains( "steam" ) || lowerName.Contains( "mist" ) || lowerName.Contains( "fog" );
		var isNameLight = lowerName.Contains( "light" ) || lowerName.Contains( "flare" ) || lowerName.Contains( "flash" ) || lowerName.Contains( "spot" ) || lowerName.Contains( "runway" );

		if ( layers.Length == 0 && (IsWorldMapEffect || FirstPerson) ) return;
		if ( layers.Length == 0 )
		{
			layers =
			[
				new ApexAssets.ApexEffectLayer
				{
					Name = EffectName,
					SpriteTexture = isNameFire || isNameLight ? ApexEffects.FallbackGlowSprite : ApexEffects.FallbackSparkSprite,
					IsAdditive = !isNameSmoke,
					Tint = new Vector3( fallbackColor.r, fallbackColor.g, fallbackColor.b ),
					Opacity = 0.85f,
					MaxParticles = 6,
					EstimatedRadius = FirstPerson ? 8f : 32f,
					IsFire = isNameFire,
					IsSmoke = isNameSmoke,
					IsLight = isNameLight,
				}
			];
		}

		var hasLight = false;

		for ( var li = 0; li < layers.Length; li++ )
		{
			var layer = layers[li];
			var classified = layer.IsFire || layer.IsSmoke || layer.IsLight || layer.IsSpark;
			var isSmoke = layer.IsSmoke || (!classified && isNameSmoke);
			var isSpark = layer.IsSpark && !isSmoke;
			var isFire = !isSmoke && !isSpark && (layer.IsFire || (!classified && isNameFire));
			var isLight = !isFire && !isSmoke && !isSpark && (layer.IsLight || (!classified && isNameLight));

			var tint = InferLayerColor( layer, fallbackColor, isFire, isSmoke );
			var modelKey = $"efct_{EffectName.ToLowerInvariant().Replace( '/', '_' )}_{li}";
			var fallbackSprite = isFire ? ApexEffects.FallbackFireSprite
				: isSmoke ? ApexEffects.FallbackSmokeSprite
				: isSpark ? ApexEffects.FallbackSparkSprite
				: ApexEffects.FallbackGlowSprite;
			var model = ApexEffects.GetSpriteModel(
				modelKey,
				layer.SpriteTexture ?? fallbackSprite,
				layer.IsAdditive,
				Vector3.One,
				layer.Opacity,
				crossed: false );

			var count = isLight || FirstPerson ? 1 : Math.Clamp( layer.MaxParticles, 1, IsWorldMapEffect ? 5 : 4 );
			var opRad = layer.RadiusMax > 0.1f ? Random.Shared.Float( layer.RadiusMin, layer.RadiusMax ) : layer.EstimatedRadius;
			var baseRadius = Math.Clamp( opRad, 4f, 180f ) * ScaleMultiplier;
			if ( isFire && IsWorldMapEffect && lowerName.Contains( "fireball" ) )
				baseRadius = MathF.Max( baseRadius, 78f );
			else if ( isSmoke && IsWorldMapEffect )
				baseRadius = Math.Clamp( opRad > 0.1f ? opRad : 28f, 14f, 65f ) * ScaleMultiplier;
			else if ( FirstPerson )
				// EFCT bounds cover the whole emitter, including travel and child layers.
				baseRadius = Math.Clamp( opRad * ScaleMultiplier * 0.06f, 0.12f, isLight ? 0.55f : 0.85f );

			for ( var k = 0; k < count; k++ )
			{
				var pGo = new GameObject( GameObject, true, $"p_{li}_{k}" );
				pGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				var mr = pGo.AddComponent<ModelRenderer>();
				mr.Model = model;
				mr.RenderType = ModelRenderer.ShadowRenderType.Off;
				var pTint = layer.HasOperatorColor
					? Color.Lerp( layer.ColorMin, layer.ColorMax, Random.Shared.Float( 0f, 1f ) )
					: tint;
				if ( isSmoke && IsWorldMapEffect )
					pTint = pTint.WithAlpha( MathF.Min( pTint.a, 0.36f ) );
				mr.Tint = pTint;
				if ( FirstPerson )
				{
					mr.RenderOptions.Game = false;
					mr.RenderOptions.Overlay = true;
				}

				var lifetime = layer.LifetimeMax > 0.05f
					? Random.Shared.Float( layer.LifetimeMin, layer.LifetimeMax )
					: (isLight ? 2.4f : isSmoke ? Random.Shared.Float( 2.8f, 4.4f ) : isFire ? Random.Shared.Float( 0.85f, 1.45f ) : Random.Shared.Float( 0.7f, 1.3f ));
				var vel = layer.HasOperatorVelocity
					? new Vector3(
						Random.Shared.Float( MathF.Min( layer.VelocityMin.x, layer.VelocityMax.x ), MathF.Max( layer.VelocityMin.x, layer.VelocityMax.x ) ),
						Random.Shared.Float( MathF.Min( layer.VelocityMin.y, layer.VelocityMax.y ), MathF.Max( layer.VelocityMin.y, layer.VelocityMax.y ) ),
						Random.Shared.Float( MathF.Min( layer.VelocityMin.z, layer.VelocityMax.z ), MathF.Max( layer.VelocityMin.z, layer.VelocityMax.z ) ) ) * ScaleMultiplier
					: isLight ? Vector3.Zero
					: isSmoke ? new Vector3( Random.Shared.Float( -18f, 18f ), Random.Shared.Float( -18f, 18f ), Random.Shared.Float( 35f, 75f ) ) * ScaleMultiplier
					: isFire ? new Vector3( Random.Shared.Float( -22f, 22f ), Random.Shared.Float( -22f, 22f ), Random.Shared.Float( 55f, 125f ) ) * ScaleMultiplier
					: new Vector3( Random.Shared.Float( -35f, 35f ), Random.Shared.Float( -35f, 35f ), Random.Shared.Float( 20f, 65f ) ) * ScaleMultiplier;

				if ( FirstPerson )
				{
					lifetime = Math.Clamp( lifetime, 0.10f, isSmoke ? 0.35f : 0.22f );
					vel = isSmoke ? Vector3.Up * 2f : isSpark ? vel.Normal * 3f : Vector3.Zero;
				}
				var jitter = baseRadius * (isLight ? 0f : 0.25f);
				_slots.Add( new ParticleSlot
				{
					Go = pGo,
					Renderer = mr,
					Phase = (k + Random.Shared.Float( 0f, 0.35f )) / count,
					Lifetime = lifetime,
					BaseSize = baseRadius * Random.Shared.Float( 0.75f, 1.25f ),
					SpinSpeed = isLight ? 12f : Random.Shared.Float( -90f, 90f ),
					SpinOffset = Random.Shared.Float( 0f, 360f ),
					Velocity = vel,
					SpawnOffset = new Vector3( Random.Shared.Float( -jitter, jitter ), Random.Shared.Float( -jitter, jitter ), Random.Shared.Float( -jitter * 0.5f, jitter * 0.5f ) ),
					BaseColor = pTint,
					IsSmoke = isSmoke,
					IsFire = isFire,
					IsSpark = isSpark,
					IsLight = isLight,
				} );
			}

			if ( !hasLight && IsWorldMapEffect && (isFire || isLight || layer.LightRadius > 8f) )
			{
				hasLight = true;
				_light = GameObject.AddComponent<PointLight>();
				_lightBaseColor = isFire ? new Color( 1.0f, 0.45f, 0.12f ) : (layer.HasOperatorColor ? layer.ColorMax : tint);
				_lightBaseIntensity = isFire ? 5.5f : 2.2f;
				_light.LightColor = _lightBaseColor * _lightBaseIntensity;
				_light.Radius = layer.LightRadius > 8f ? Math.Clamp( layer.LightRadius, 80f, 800f ) : Math.Clamp( baseRadius * 4.5f, 140f, 650f );
				_light.Shadows = false;
			}
		}
	}

	private static Color InferLayerColor( ApexAssets.ApexEffectLayer layer, Color fallback, bool isFire, bool isSmoke )
	{
		var t = layer.Tint;
		if ( t != Vector3.One )
			return new Color( t.x, t.y, t.z );
		if ( layer.SpriteTexture is not null ) return Color.White;
		if ( isSmoke ) return new Color( 0.55f, 0.58f, 0.62f );
		return isFire ? new Color( 1f, 0.52f, 0.14f ) : fallback;
	}

	protected override void OnUpdate()
	{
		if ( MaxDuration > 0f && _age >= MaxDuration )
		{
			GameObject.Destroy();
			return;
		}
		if ( Anchor is not null )
		{
			if ( !Anchor.IsValid() )
			{
				GameObject.Destroy();
				return;
			}
			WorldTransform = Anchor.WorldTransform;
		}

		var cam = Scene?.Camera;
		if ( !cam.IsValid() )
			return;

		if ( IsWorldMapEffect && _sleepingFar && Time.Now < _nextFarCheck )
			return;

		var camPos = cam.WorldPosition;
		if ( IsWorldMapEffect && WorldPosition.DistanceSquared( camPos ) > 4800f * 4800f )
		{
			if ( !_sleepingFar )
			{
				_sleepingFar = true;
				foreach ( var s in _slots )
					if ( s.Renderer.IsValid() ) s.Renderer.Enabled = false;
				if ( _light.IsValid() ) _light.Enabled = false;
			}
			_nextFarCheck = Time.Now + 0.55f + (GetHashCode() & 31) * 0.015f;
			return;
		}
		_sleepingFar = false;

		if ( !_initialized && !Application.IsDedicatedServer && !string.IsNullOrWhiteSpace( EffectName ) )
			BuildSlots();
		var dt = Time.Delta;
		var basePos = WorldPosition;
		var baseRot = WorldRotation;

		foreach ( var s in _slots )
		{
			if ( !s.Go.IsValid() || !s.Renderer.IsValid() )
				continue;
			s.Renderer.Enabled = true;
			s.Phase = (s.Phase + dt / s.Lifetime) % 1f;
			var p = s.Phase;

			if ( s.IsLight )
			{
				var pulse = 0.82f + 0.18f * MathF.Sin( _age * 6f + s.SpinOffset );
				s.Go.WorldPosition = basePos;
				var toCam = (camPos - basePos).Normal;
				s.Go.WorldRotation = (toCam.LengthSquared > 1e-4f ? Rotation.LookAt( toCam ) : Rotation.Identity) * Rotation.FromRoll( _age * s.SpinSpeed + s.SpinOffset );
				s.Go.WorldScale = new Vector3( s.BaseSize * pulse );
				s.Renderer.Tint = s.BaseColor.WithAlpha( s.BaseColor.a * pulse );
				continue;
			}

			var localOff = s.SpawnOffset + s.Velocity * (p * s.Lifetime);
			if ( s.IsSmoke || s.IsFire )
			{
				var swirl = MathF.Sin( p * MathF.Tau + s.SpinOffset ) * s.BaseSize * 0.18f * p;
				localOff += new Vector3( swirl, MathF.Cos( p * MathF.Tau + s.SpinOffset ) * s.BaseSize * 0.18f * p, 0f );
			}

			var worldPos = (s.IsSmoke || s.IsFire) && !FirstPerson ? basePos + localOff : basePos + baseRot * localOff;
			var dir = camPos - worldPos;
			var billboard = dir.LengthSquared > 1e-4f ? Rotation.LookAt( dir.Normal ) : Rotation.Identity;
			s.Go.WorldPosition = worldPos;
			s.Go.WorldRotation = billboard * Rotation.FromRoll( s.SpinOffset + s.SpinSpeed * p * s.Lifetime );

			var fadeIn = Math.Clamp( p * 5f, 0f, 1f );
			var fadeOut = Math.Clamp( (1f - p) * 2.2f, 0f, 1f );
			var alpha = fadeIn * fadeOut;

			var scale = s.IsSmoke
				? s.BaseSize * (0.55f + 1.65f * p)
				: s.IsFire
					? s.BaseSize * (0.65f + 0.55f * MathF.Sin( p * MathF.PI ))
					: s.BaseSize * (0.4f + 0.8f * (1f - p));
			s.Go.WorldScale = new Vector3( scale );

			s.Renderer.Tint = s.BaseColor.WithAlpha( s.BaseColor.a * alpha );
		}

		if ( _light.IsValid() )
		{
			_light.Enabled = true;
			var flicker = 0.82f + 0.18f * MathF.Sin( _age * 17f ) * MathF.Cos( _age * 11.3f );
			_light.LightColor = _lightBaseColor * (_lightBaseIntensity * flicker);
		}
	}

	protected override void OnPreRender()
	{
		SyncToAnchor();
	}

	internal void SyncToAnchor()
	{
		if ( !Anchor.IsValid() || _sleepingFar || _slots.Count == 0 )
			return;
		var cam = Scene?.Camera;
		if ( !cam.IsValid() )
			return;
		WorldTransform = Anchor.WorldTransform;
		var basePos = WorldPosition;
		var baseRot = WorldRotation;
		var camPos = cam.WorldPosition;
		foreach ( var s in _slots )
		{
			if ( !s.Go.IsValid() ) continue;
			var p = s.Phase;
			if ( s.IsLight )
			{
				s.Go.WorldPosition = basePos;
				var toCam = (camPos - basePos).Normal;
				s.Go.WorldRotation = (toCam.LengthSquared > 1e-4f ? Rotation.LookAt( toCam ) : Rotation.Identity) * Rotation.FromRoll( _age * s.SpinSpeed + s.SpinOffset );
				continue;
			}
			var localOff = s.SpawnOffset + s.Velocity * (p * s.Lifetime);
			var worldPos = (s.IsSmoke || s.IsFire) && !FirstPerson ? basePos + localOff : basePos + baseRot * localOff;
			var dir = camPos - worldPos;
			var billboard = dir.LengthSquared > 1e-4f ? Rotation.LookAt( dir.Normal ) : Rotation.Identity;
			s.Go.WorldPosition = worldPos;
			s.Go.WorldRotation = billboard * Rotation.FromRoll( s.SpinOffset + s.SpinSpeed * p * s.Lifetime );
		}
	}
}

/// <summary>Live-updated HDR multi-layer energy beam (outer plasma bloom + white-hot core + crackle helix) rendered directly via <see cref="SceneCustomObject"/>.</summary>
[Hide]
public sealed class ApexLiveBeam : Component
{
	private static Material _beamMat;
	private static Material _beamMatFp;

	private SceneCustomObject _so;
	private Material _mat;
	private PointLight _light;
	private Color _outerColor;
	private Color _coreColor;
	private bool _firstPerson;
	private bool _visible;
	private Vector3 _start;
	private Vector3 _end;
	private float _outerWidth = 12f;
	private float _coreWidth = 4f;
	private float _intensity = 1f;
	private Vertex[] _verts;
	private ushort[] _indices;
	private int _quadCount;
	private const int ArcSegs = 28;
	private const int TotalQuads = 2 + ArcSegs; // outer glow + hot core + crackle arc

	private static Material GetBeamMaterial( bool firstPerson )
	{
		ref var cache = ref (firstPerson ? ref _beamMatFp : ref _beamMat);
		if ( cache is not null ) return cache;
		var mat = Material.Create( $"source1/r5/fx/hdr_beam{(firstPerson ? "_fp" : "")}.vmat", "shaders/source1/r5_particle.shader", anonymous: false );
		mat.SetFeature( "F_ADDITIVE", 1 );
		mat.SetFeature( "F_DOUBLE_SIDED", 1 );
		mat.Set( "g_tColor", ApexEffects.FallbackBeamSprite );
		mat.Set( "g_tRamp", Texture.White );
		mat.Set( "g_tAlbedoMultiply", Texture.White );
		mat.Set( "g_tRefractNormal", Texture.White );
		mat.Set( "g_flHasRamp", 0f );
		mat.Set( "g_flHasAlbedoMultiply", 0f );
		mat.Set( "g_flHasFlipbookBlend", 0f );
		mat.Set( "g_flRefractMode", 0f );
		mat.Set( "g_flOverbright", 4.5f );
		mat.Set( "g_flAlphaFromLuma", 0f );
		mat.Set( "g_flMultiplyAlpha", 0f );
		mat.Set( "g_flAdditiveBlendWeight", 0f );
		mat.Set( "g_flDepthFeatherScale", 0f );
		mat.Set( "g_flAlphaErosion", 0f );
		mat.Set( "g_flAlphaTestRef", 0f );
		mat.Set( "g_vUv1RotScale", new Vector4( 1f, 0f, 0f, 1f ) );
		mat.Set( "g_vUv1Translate", Vector4.Zero );
		mat.Set( "g_vUv2RotScale", new Vector4( 1f, 0f, 0f, 1f ) );
		mat.Set( "g_vUv2Translate", Vector4.Zero );
		mat.Set( "g_vAlphaEdgeFade", new Vector4( 0f, 1f, 1f, 0f ) );
		mat.Set( "g_vAlphaDistFade", new Vector4( 0f, 1f, 0f, 0f ) );
		mat.Set( "g_flFogEnabled", 0f );
		cache = mat;
		return mat;
	}

	public void Setup( Color outerColor, Color coreColor, bool firstPerson )
	{
		_outerColor = outerColor;
		_coreColor = coreColor;
		_firstPerson = firstPerson;
		_mat = GetBeamMaterial( firstPerson );
		_verts = new Vertex[TotalQuads * 4];
		_indices = new ushort[TotalQuads * 6];
		for ( var q = 0; q < TotalQuads; q++ )
		{
			var v = (ushort)(q * 4);
			var i = q * 6;
			_indices[i] = v;
			_indices[i + 1] = (ushort)(v + 1);
			_indices[i + 2] = (ushort)(v + 2);
			_indices[i + 3] = v;
			_indices[i + 4] = (ushort)(v + 2);
			_indices[i + 5] = (ushort)(v + 3);
		}

		if ( Scene?.SceneWorld is { } world )
		{
			_so = new SceneCustomObject( world )
			{
				Transform = global::Transform.Zero,
				Batchable = false,
				RenderOverride = RenderBeam,
				RenderingEnabled = false,
			};
			_so.Flags.CastShadows = false;
			_so.Flags.IsTranslucent = true;
			_so.Flags.IsOpaque = false;
			_so.Flags.IsStatic = false;
			if ( firstPerson )
			{
				_so.Flags.ExcludeGameLayer = true;
				_so.Flags.OverlayLayer = true;
			}
		}

		if ( !firstPerson )
		{
			_light = GameObject.AddComponent<PointLight>();
			_light.LightColor = outerColor * 4.5f;
			_light.Radius = 200f;
			_light.Shadows = false;
		}
		SetVisible( false );
	}

	public void SetColors( Color outerColor, Color coreColor )
	{
		_outerColor = outerColor;
		_coreColor = coreColor;
	}

	public void SetVisible( bool visible )
	{
		_visible = visible;
		if ( _so.IsValid() ) _so.RenderingEnabled = visible;
		if ( _light.IsValid() ) _light.Enabled = visible;
	}

	public void SetEndpoints( Vector3 start, Vector3 end, float outerWidth, float coreWidth, float intensity = 1f )
	{
		var delta = end - start;
		var len = delta.Length;
		if ( len < 0.2f || intensity <= 0.01f )
		{
			SetVisible( false );
			return;
		}
		_start = start;
		_end = end;
		_outerWidth = outerWidth;
		_coreWidth = coreWidth;
		_intensity = Math.Clamp( intensity, 0f, 1f );
		if ( !_visible ) SetVisible( true );

		if ( _so.IsValid() )
		{
			var pad = MathF.Max( outerWidth * 2f, 64f );
			var lo = Vector3.Min( start, end ) - new Vector3( pad );
			var hi = Vector3.Max( start, end ) + new Vector3( pad );
			_so.Bounds = new BBox( lo, hi );
		}
		if ( _light.IsValid() )
		{
			var flicker = 0.90f + 0.10f * MathF.Sin( Time.Now * 48f );
			WorldPosition = end;
			_light.LightColor = _outerColor * (5.5f * _intensity * flicker);
		}
		RebuildGeometry();
	}

	protected override void OnPreRender()
	{
		if ( _visible ) RebuildGeometry();
	}

	private void RebuildGeometry()
	{
		if ( !_visible || _verts is null || Scene?.Camera is not { IsValid: true } cam )
		{
			_quadCount = 0;
			return;
		}
		var delta = _end - _start;
		var len = delta.Length;
		if ( len < 0.2f ) { _quadCount = 0; return; }

		var dir = delta / len;
		var camPos = cam.WorldPosition;
		var mid = (_start + _end) * 0.5f;
		var toCam = (camPos - mid).Normal;
		var side = Vector3.Cross( dir, toCam );
		side = side.LengthSquared > 1e-4f ? side.Normal : cam.WorldRotation.Right;
		var up = Vector3.Cross( side, dir ).Normal;

		var flicker = 0.92f + 0.08f * MathF.Sin( Time.Now * 54f );
		var wOuter = _outerWidth * 0.5f * flicker;
		var wCore = _coreWidth * 0.5f;
		var cOuter = (Color32)_outerColor.WithAlpha( _intensity );
		var cCore = (Color32)_coreColor.WithAlpha( _intensity );
		var cArc = (Color32)Color.Lerp( _outerColor, _coreColor, 0.45f ).WithAlpha( _intensity * 0.85f );

		var q = 0;
		void EmitRibbon( Vector3 a, Vector3 b, Vector3 halfW, Color32 col )
		{
			var n = (camPos - (a + b) * 0.5f).Normal;
			var t = halfW.LengthSquared > 1e-5f ? halfW.Normal : side;
			var tan4 = new Vector4( t.x, t.y, t.z, 1f );
			var idx = q++ * 4;
			_verts[idx] = new Vertex { Position = a - halfW, Normal = n, Tangent = tan4, TexCoord0 = new Vector4( 0f, 1f, 0f, 0f ), Color = col };
			_verts[idx + 1] = new Vertex { Position = a + halfW, Normal = n, Tangent = tan4, TexCoord0 = new Vector4( 0f, 0f, 0f, 0f ), Color = col };
			_verts[idx + 2] = new Vertex { Position = b + halfW, Normal = n, Tangent = tan4, TexCoord0 = new Vector4( 1f, 0f, 0f, 0f ), Color = col };
			_verts[idx + 3] = new Vertex { Position = b - halfW, Normal = n, Tangent = tan4, TexCoord0 = new Vector4( 1f, 1f, 0f, 0f ), Color = col };
		}

		var distScale = Math.Clamp( mid.Distance( camPos ) / 700f, 1f, 2.2f );
		EmitRibbon( _start, _end, side * (wOuter * distScale), cOuter );
		EmitRibbon( _start, _end, side * (wCore * distScale), cCore );

		var arcRadius = wOuter * 0.65f * distScale;
		var arcHalfW = side * MathF.Max( 0.8f, wCore * 0.42f * distScale );
		var phase = Time.Now * 24f;
		var prev = _start;
		for ( var i = 1; i <= ArcSegs; i++ )
		{
			var t = i / (float)ArcSegs;
			var env = MathF.Sin( t * MathF.PI );
			var ang = t * MathF.Tau * 2.5f + phase;
			var pt = Vector3.Lerp( _start, _end, t ) + (side * MathF.Cos( ang ) + up * MathF.Sin( ang )) * (arcRadius * env);
			EmitRibbon( prev, pt, arcHalfW, cArc );
			prev = pt;
		}
		_quadCount = q;
	}

	private void RenderBeam( SceneObject so )
	{
		if ( !_visible || _quadCount <= 0 || _mat is null || _verts is null )
			return;
		Graphics.Draw( _verts.AsSpan( 0, _quadCount * 4 ), _quadCount * 4, _indices.AsSpan( 0, _quadCount * 6 ), _quadCount * 6, _mat, so.Attributes );
	}

	protected override void OnDestroy()
	{
		_so?.Delete();
		_so = null;
		base.OnDestroy();
	}
}

/// <summary>One-shot fading high-energy beam (Charge Rifle full railgun blast).</summary>
[Hide]
public sealed class ApexTimedBeam : Component
{
	public Vector3 Start;
	public Vector3 End;
	public Color OuterColor = new( 1.0f, 0.46f, 0.08f );
	public Color CoreColor = new( 1.0f, 0.96f, 0.82f );
	public float OuterWidth = 12f;
	public float CoreWidth = 4.2f;
	public float Duration = 0.34f;

	private ApexLiveBeam _beam;
	private TimeSince _age = 0;

	protected override void OnStart()
	{
		_beam = GameObject.AddComponent<ApexLiveBeam>();
		_beam.Setup( OuterColor, CoreColor, firstPerson: false );
		_beam.SetEndpoints( Start, End, OuterWidth, CoreWidth, 1f );
	}

	protected override void OnUpdate()
	{
		var t = _age / MathF.Max( 0.02f, Duration );
		if ( t >= 1f )
		{
			GameObject.Destroy();
			return;
		}
		var fade = 1f - t * t;
		var widthScale = 1f - 0.55f * t;
		_beam?.SetEndpoints( Start, End, OuterWidth * widthScale, CoreWidth * widthScale, fade );
	}
}

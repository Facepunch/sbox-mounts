using IdTech3.Formats;

namespace IdTech3.jedi;

public abstract partial class JediMount
{
	private Shader surfaceShader;
	private Shader effectLineShader;
	private async System.Threading.Tasks.Task CompileShaderAndFinish()
	{
		try
		{
			var shader = await LoadMountShader( "shaders/jediacademy_stage.shader" );
			if ( shader?.IsValid != true || shader.IsError )
				throw new InvalidOperationException( "Jedi Academy surface shader compilation failed" );
			var lineShader = await LoadMountShader( "shaders/jediacademy_line.shader" );
			if ( lineShader?.IsValid != true || lineShader.IsError )
				throw new InvalidOperationException( "Jedi Academy line shader compilation failed" );
			lock ( gate )
			{
				surfaceShader = shader;
				effectLineShader = lineShader;
				IsMounted = true;
			}
		}
		catch
		{
			Shutdown();
			throw;
		}
	}

	private static async Task<Shader> LoadMountShader( string path )
	{
		await GameTask.MainThread();
		var shader = Shader.Load( path );
		if ( shader?.IsValid == true && !shader.IsError )
			return shader;
		if ( Application.IsEditor )
			return await Shader.CompileFileAsync( path, default );
		throw new InvalidOperationException( $"Missing compiled Jedi Academy shader: {path}" );
	}

	private ShaderLibrary shaderLibrary;
	public int ShaderCount => shaderLibrary?.Count ?? 0;
	public string[] ShaderNames => shaderLibrary?.All.Select( shader => shader.Name ).OrderBy( name => name, StringComparer.Ordinal ).ToArray() ?? [];

	public bool IsCollisionSolid( string shader )
	{
		lock ( gate )
			return shaderLibrary?.Find( ShaderKey( shader ) )?.NonSolid != true;
	}

	private static string ShaderKey( string path )
	{
		path = Normalize( path );
		if ( path == null )
			return null;
		return System.IO.Path.GetExtension( path ) is ".jpg" or ".png" or ".tga" ? System.IO.Path.ChangeExtension( path, null ) : path;
	}

	private string ResolveImage( string name )
	{
		var path = Normalize( name );
		if ( path == null || path.StartsWith( '$' ) )
			return null;
		if ( fileSystem.Exists( path ) )
			return path;
		var stem = System.IO.Path.GetExtension( path ) is ".jpg" or ".png" or ".tga" ? System.IO.Path.ChangeExtension( path, null ) : path;
		foreach ( var extension in new[]
		{
			".tga",
			".jpg",
			".png"
		}

		)
			if ( fileSystem.Exists( stem + extension ) )
				return stem + extension;
		return null;
	}

	public JediMaterialPlan DescribeMaterial( string path )
	{
		lock ( gate )
		{
			var key = ShaderKey( path ) ?? "__missing";
			var shader = shaderLibrary?.Find( key );
			if ( shader == null )
				return new JediMaterialPlan { ShaderName = key, TexturePath = ResolveImage( path ), Lit = true, DepthWrite = true };

			// Prefer a base-UV image to a reflection overlay on the single-stage Academy shader.
			var images = shader.Stages.Where( s => !s.IsLightmap && (s.Map != null || s.IsWhiteImage) );
			var stage = images.FirstOrDefault( s => s.TcGen != TcGen.Environment ) ?? images.FirstOrDefault();
			var plan = new JediMaterialPlan
			{
				ShaderName = key,
				Source = shader.SourceFile,
				Stage = stage,
				Cull = shader.Cull switch { CullMode.None => 1, CullMode.Back => 2, _ => 0 },
				TexturePath = ResolveImage( stage?.Map ) ?? ResolveImage( shader.EditorImage ) ?? ResolveImage( path )
			};
			if ( stage == null )
			{
				plan.DepthWrite = true;
				plan.Limitations.Add( "No drawable image stage; editor image used if available" );
				return plan;
			}

			plan.Clamp = stage.Clamp;
			plan.Blend = (stage.Src, stage.Dst) switch
			{
				(BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha) => 1,
				(BlendFactor.One, BlendFactor.One) => 2,
				(BlendFactor.SrcAlpha, BlendFactor.One) => 3,
				_ => 0
			};
			plan.Lit = stage.RgbGen == RgbGen.LightingDiffuse || shader.Stages.Any( s => s.IsLightmap );
			plan.DepthWrite = plan.Blend == 0 || stage.HasDepthWriteKeyword;
			plan.AlphaTest = (int)stage.AlphaFunc;
			plan.Tint = new Vector4( stage.ConstColor.x, stage.ConstColor.y, stage.ConstColor.z, stage.ConstAlpha );

			if ( plan.TexturePath == null && !stage.IsWhiteImage )
				plan.Limitations.Add( "Image not found: " + stage.Map );
			if ( shader.Stages.Count( s => !s.IsLightmap ) > 1 )
				plan.Limitations.Add( "Additional stages not rendered" );
			if ( stage.Maps.Count > 1 )
				plan.Limitations.Add( "Model material uses first animation frame" );
			return plan;
		}
	}

	private static int WaveKind( WaveFunc wave ) => wave switch
	{
		WaveFunc.Sin => 1,
		WaveFunc.Square => 2,
		WaveFunc.Triangle => 3,
		WaveFunc.Sawtooth => 4,
		WaveFunc.InverseSawtooth => 5,
		_ => 0
	};

	private static void SetWave( Material material, string prefix, WaveForm wave )
	{
		material.Set( prefix + "Kind", WaveKind( wave.Func ) );
		material.Set( prefix + "Wave", new Vector4( wave.Base, wave.Amp, wave.Phase, wave.Freq ) );
	}
	private Material CreateShaderMaterial( string path )
	{
		var plan = DescribeMaterial( path );
		Texture texture = Texture.White;
		if ( plan.TexturePath != null && !textures.TryGetValue( plan.TexturePath, out texture ) )
		{
			using var bitmap = Bitmap.CreateFromBytes( ReadFile( plan.TexturePath ) );
			if ( bitmap == null )
				throw new System.IO.InvalidDataException( $"Cannot decode {plan.TexturePath}" );
			texture = bitmap.ToTexture();
			textures[plan.TexturePath] = texture;
		}

		var material = Material.FromShader( surfaceShader ).CreateCopy( $"jediacademy/{path}.stage.vmat" );
		material.SetFeature( "F_TRANSLUCENT", plan.Blend != 0 ? 1 : 0 );
		material.SetFeature( "F_JKA_BLEND", plan.Blend );
		material.SetFeature( "F_JKA_CULL", plan.Cull );
		material.SetFeature( "F_JKA_DEPTH_WRITE", plan.DepthWrite ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", plan.AlphaTest != 0 ? 1 : 0 );
		material.Set( "g_tColor", texture );
		material.Set( "g_nJkaLit", plan.Lit ? 1 : 0 );
		material.Set( "g_nJkaClamp", plan.Clamp ? 1 : 0 );
		material.Set( "g_nJkaAlphaTest", plan.AlphaTest );
		material.Set( "g_vJkaTint", plan.Tint );
		var stage = plan.Stage;
		SetWave( material, "g_nJkaRgb", stage?.RgbWave ?? default );
		SetWave( material, "g_nJkaAlpha", stage?.AlphaWave ?? default );
		for ( int i = 0; i < Math.Min( stage?.TcMods.Count ?? 0, 4 ); i++ )
		{
			var mod = stage.TcMods[i];
			var kind = mod.Type switch
			{
				TcModType.Scroll => 1,
				TcModType.Scale => 2,
				TcModType.Rotate => 3,
				TcModType.Transform => 4,
				TcModType.Stretch => 5,
				_ => 0
			};
			material.Set( $"g_nJkaTc{i}", kind );
			material.Set( $"g_vJkaTc{i}", kind == 5
				? new Vector4( WaveKind( mod.Wave.Func ), mod.Wave.Base, mod.Wave.Amp, mod.Wave.Phase )
				: new Vector4( mod.P0, mod.P1, mod.P2, mod.P3 ) );
			material.Set( $"g_vJkaExtra{i}", kind == 5 ? new Vector4( mod.Wave.Freq, 0, 0, 0 ) : new Vector4( mod.P4, mod.P5, 0, 0 ) );
		}
		return material;
	}
	private readonly Dictionary<string, Material> materials = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Texture> textures = new( StringComparer.OrdinalIgnoreCase );
	public Material LoadMaterial( string path )
	{
		lock ( gate )
		{
			path = Normalize( path ) ?? "__missing";
			if ( materials.TryGetValue( path, out var material ) )
				return material;
			material = CreateShaderMaterial( path );
			materials[path] = material;
			return material;
		}
	}
}

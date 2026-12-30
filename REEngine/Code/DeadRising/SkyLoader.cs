using Sandbox;
using Sandbox.Mounting;
using System;
using System.IO;

namespace REEngine.DeadRising;

internal static class SkyLoader
{
	internal static Texture Image( byte[] bytes, string name = null )
	{
		var data = new AssetData( bytes );
		int width = data.U16( 8 ), height = data.U16( 10 );
		if ( data.I32( 0 ) != 0x584554 || data.I32( 4 ) != 240606151 || data.I32( 16 ) != 95 ||
			width == 0 || width != 2 * height || height % 4 != 0 || data.I32( 48 ) != width * 4 ||
			data.I32( 52 ) != width * height )
			throw new InvalidDataException( "Expected a BC6H panorama." );
		int start = data.Address( 40, width * height );
		var texture = Texture.Create( width, height, ImageFormat.BC6H )
			.WithData( data.Bytes.AsSpan( start, width * height ).ToArray() );
		if ( name is not null ) texture = texture.WithName( name );
		return texture.Finish();
	}

	internal static Material Surface( string name, Texture image )
	{
		var material = Material.Create( name, "shaders/standard.shader" );
		material.Set( "g_tColor", image );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Set( "g_vColorTint", Vector3.One * 2.15f );
		material.SetFeature( "F_UNLIT", 1 );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		return material;
	}

	internal static void Add( MapSource source, GameObject root, string prefix )
	{
		var image = Image( source.Texture( "light/ibl/t_sunrise_ibl" ) );
		var material = Surface( $"{prefix}_sky", image );

		// Only the upper hemisphere of the light probe contains sky.
		// Extend the horizon below eye level when looking down from a roof.
		const int cols = 96, rows = 48;
		const float radius = 48000;
		var vertices = new SimpleVertex[(cols + 1) * (rows + 1)];
		var indices = new int[rows * cols * 6];
		int cursor = 0;
		for ( int y = 0; y <= rows; ++y )
		{
			float v = (float)y / rows;
			float pitch = v * MathF.PI;
			for ( int x = 0; x <= cols; ++x )
			{
				float u = (float)x / cols;
				float yaw = u * MathF.Tau;
				var normal = new Vector3( MathF.Sin( pitch ) * MathF.Cos( yaw ), MathF.Sin( pitch ) * MathF.Sin( yaw ), MathF.Cos( pitch ) );
				var uv = new Vector2( u, Math.Clamp( v * 0.87f, 0.002f, 0.435f ) );
				int i = y * (cols + 1) + x;
				vertices[i] = new SimpleVertex( normal * radius, -normal, Vector3.Forward, uv );
				if ( x == cols || y == rows ) continue;
				indices[cursor++] = i;
				indices[cursor++] = i + 1;
				indices[cursor++] = i + cols + 1;
				indices[cursor++] = i + cols + 1;
				indices[cursor++] = i + 1;
				indices[cursor++] = i + cols + 2;
			}
		}

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		mesh.Bounds = new BBox( -Vector3.One * radius, Vector3.One * radius );
		var sky = new GameObject( root, true, "Sky" );
		var renderer = sky.AddComponent<ModelRenderer>();
		renderer.Model = Model.Builder.WithName( $"{prefix}_dome" ).AddMesh( mesh ).Create();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		sky.AddComponent<WillametteSky>();
	}
}

internal sealed class SkyTextureLoader( PakArchive.Entry entry ) : ResourceLoader<GameMount>
{
	protected override object Load() => SkyLoader.Image( entry.Read( Host.Open ), Path );
}

internal sealed class SkyMaterialLoader( string name ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var image = Texture.Load( $"mount://{Host.Ident}/textures/sky/{name}.vtex" );
		return SkyLoader.Surface( Path, image );
	}
}

public sealed class WillametteSky : Component, Component.ExecuteInEditor
{
	protected override void OnUpdate()
	{
		var camera = MapLoader.View( Scene );
		if ( !camera.IsValid() ) return;
		WorldPosition = camera.WorldPosition;
		if ( camera.ZFar < 55000 ) camera.ZFar = 55000;
	}
}

using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BlueCastle;

internal static class SkyLoader
{
	internal static void Add( GameMount mount, GameObject root, string name )
	{
		// Avoid the black padding at the bottom of the day and sunset textures.
		const float horizon = 0.98f;
		bool city = mount is DeadRising3Mount;
		using var stream = mount.OpenMapFile( $"{FortuneCity.Environment}/skybox.big" );
		if ( stream is null || stream.Length is < 24 or > 1048576 ) return;
		var data = new byte[(int)stream.Length];
		stream.ReadExactly( data );
		var material = Surface( $"{mount.Ident}_{name}_sky", city ? CitySky( mount ) : Gradient( mount, name ) );
		var builder = Model.Builder.WithName( $"{mount.Ident}_{name}_dome" );
		int sections = 0;
		foreach ( var scene in MapGeometry.Read( data, city ) )
		{
			foreach ( var draw in scene.Draws )
			{
				var vertices = new List<SimpleVertex>();
				var indices = new List<int>();
				var ids = new Dictionary<int, int>();
				var rim = new List<(float U, int Index, Vector3 Direction)>();
				int Vertex( int id )
				{
					if ( ids.TryGetValue( id, out var index ) ) return index;
					var (x, y, z) = draw.Point( scene.Data, id );
					if ( city ) y -= 4.533f;
					var direction = new Vector3( z, x, y ).Normal;
					var uv = new Vector2( 0.5f, Math.Clamp( direction.z, 0.002f, 0.998f ) );
					if ( city )
					{
						var (u, v) = draw.TexCoord( scene.Data, id );
						uv = new Vector2( u, MathF.Min( v, horizon ) );
						if ( direction.z < 0 ) rim.Add( (u, vertices.Count, direction.WithZ( 0 ).Normal) );
					}
					ids[id] = index = vertices.Count;
					vertices.Add( new SimpleVertex( direction * 48000, -direction, Vector3.Forward, uv ) );
					return index;
				}
				foreach ( var (a, b, c) in draw.Triangles( scene.Data ) )
				{
					indices.Add( Vertex( a ) );
					indices.Add( Vertex( b ) );
					indices.Add( Vertex( c ) );
				}
				if ( indices.Count == 0 ) continue;
				// Los Perdidos supplies only the upper hemisphere. Carry the
				// horizon below the skyline without exposing the clear color.
				// Keep each longitude aligned as the rings narrow toward the pole.
				rim.Sort( ( a, b ) => a.U.CompareTo( b.U ) );
				for ( int ring = 1; ring <= 12 && rim.Count > 0; ring++ )
				{
					float pitch = ring * (MathF.PI / 24);
					int previous = -1;
					for ( int i = 0; i < rim.Count; ++i )
					{
						var (u, top, axis) = rim[i];
						var direction = ring == 12 ? Vector3.Down : axis * MathF.Cos( pitch ) + Vector3.Down * MathF.Sin( pitch );
						int bottom = vertices.Count;
						vertices.Add( new SimpleVertex( direction * 48000, -direction, Vector3.Forward, new Vector2( u, horizon ) ) );
						if ( previous >= 0 )
						{
							indices.AddRange( [previous, top, bottom] );
							if ( ring < 12 ) indices.AddRange( [bottom, bottom - 1, previous] );
						}
						previous = top;
						rim[i] = (u, bottom, axis);
					}
				}
				var mesh = new Mesh( material );
				mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray() );
				mesh.CreateIndexBuffer( indices.Count, indices.ToArray() );
				mesh.Bounds = new BBox( -Vector3.One * 48000, Vector3.One * 48000 );
				builder.AddMesh( mesh );
				sections++;
			}
		}
		if ( sections == 0 ) return;
		var go = new GameObject( root, true, "Sky" );
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = builder.Create();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		go.AddComponent<SkyDome>();
	}

	static Texture CitySky( GameMount mount )
	{
		using var source = mount.OpenMapFile( CityImages );
		return CityImage( BigArchive.Open( source )["day_sky"].Read( source ) );
	}

	internal const string CityImages = FortuneCity.Environment + "/skybox.tex";

	internal static Texture CityImage( byte[] bytes, string name = null )
	{
		if ( bytes.Length < 24 ) throw new InvalidDataException( "Truncated HDR sky." );
		int w = BitConverter.ToUInt16( bytes, 4 ), h = BitConverter.ToUInt16( bytes, 6 );
		int table = BitConverter.ToInt32( bytes, 16 );
		if ( table < 20 || table > bytes.Length - 8 ) throw new InvalidDataException( "Invalid sky mip table." );
		int offset = BitConverter.ToInt32( bytes, table );
		if ( bytes[8] != 39 || w == 0 || h == 0 || w % 4 != 0 || h % 4 != 0 ||
			offset < 24 || offset + (long)w * h != bytes.Length ) throw new InvalidDataException( "Invalid HDR sky." );
		var texture = Texture.Create( w, h, ImageFormat.BC6H ).WithData( bytes[offset..] );
		if ( name is not null ) texture = texture.WithName( name );
		return texture.Finish();
	}

	internal static Material Surface( string name, Texture image )
	{
		var material = Material.Create( name, "shaders/standard.shader" );
		material.Set( "g_tColor", image );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.SetFeature( "F_UNLIT", 1 );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		return material;
	}

	// Fortune City stores hourly horizon, middle and zenith colors instead
	// of a sky image. Sample the daytime column of the current area.
	static Texture Gradient( GameMount mount, string area )
	{
		string profile = area switch
		{
			"main_menu" or "fortune_exterior" or "arena_backstage" or "palisades_mall" or "south_plaza" => area,
			"rooftop_yucatan" => "yucatan_roof_exterior",
			_ when area.StartsWith( "rooftop_" ) => "fortune_exterior",
			"underground" or "underground_intact" or "boss_battle_train" => "underground_sky",
			"royal_flush" => "royal_flush_mall",
			"food_barn" => "food_court",
			_ => "fortune_interior"
		};
		using var stream = mount.OpenMapFile( FortuneCity.Definitions );
		var bytes = BigArchive.Open( stream )[profile + ".csv"].Read( stream );
		var colors = new Dictionary<string, float>();
		foreach ( var row in Encoding.Latin1.GetString( bytes ).Split( '\n' ) )
		{
			if ( !row.StartsWith( "mSky" ) ) continue;
			var values = row.Split( ',' );
			if ( values.Length >= 14 && float.TryParse( values[13], CultureInfo.InvariantCulture, out float value ) )
				colors[values[0]] = value;
		}
		var pixels = new byte[4 * 256 * 4];
		float middle = Math.Clamp( colors["mSkyMidPoint"], 0.01f, 0.99f );
		Vector3 Band( int n ) => new( colors[$"mSkyColor{n}.x"], colors[$"mSkyColor{n}.y"], colors[$"mSkyColor{n}.z"] );
		var horizon = Band( 1 );
		var mid = Band( 2 );
		var zenith = Band( 3 );
		for ( int y = 0; y < 256; y++ )
		{
			float t = y / 255f;
			var color = t < middle ? Vector3.Lerp( horizon, mid, t / middle ) :
				Vector3.Lerp( mid, zenith, (t - middle) / (1 - middle) );

			// The curves are HDR. Compress the peak of each row with a
			// shared scale so a bright horizon retains its color ratios.
			float peak = MathF.Max( color.x, MathF.Max( color.y, color.z ) );
			float scale = 1 / MathF.Sqrt( 1 + peak * peak );
			byte Encode( float v ) => (byte)(255 * MathF.Sqrt( Math.Clamp( v * scale, 0, 1 ) ));
			for ( int x = 0; x < 4; x++ )
			{
				int i = (y * 4 + x) * 4;
				pixels[i] = Encode( color.x );
				pixels[i + 1] = Encode( color.y );
				pixels[i + 2] = Encode( color.z );
				pixels[i + 3] = 255;
			}
		}
		return Texture.Create( 4, 256, ImageFormat.RGBA8888 ).WithData( pixels ).Finish();
	}
}

internal sealed class SkyTextureLoader( Entry entry ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var file = Host.OpenMapFile( SkyLoader.CityImages );
		return SkyLoader.CityImage( entry.Read( file ), Path );
	}
}

internal sealed class SkyMaterialLoader( string name ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var image = Texture.Load( $"mount://{Host.Ident}/textures/sky/{name}.vtex" );
		return SkyLoader.Surface( Path, image );
	}
}

public sealed class SkyDome : Component, Component.ExecuteInEditor
{
	protected override void OnUpdate()
	{
		var camera = MapLoader.View( Scene );
		if ( !camera.IsValid() ) return;
		WorldPosition = camera.WorldPosition;
		if ( camera.ZFar < 55000 ) camera.ZFar = 55000;
	}
}

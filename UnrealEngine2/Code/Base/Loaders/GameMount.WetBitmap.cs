using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	string BitmapUri( UnrealPackage package, int reference, string owner )
	{
		string folder = package.ClassName( reference ) == "WetTexture" ? "textures/WetTexture" : "textures";
		return AssetUri( package, folder, package.ObjectPath( reference, owner ), "vtex" );
	}

	sealed class WetMaterial( WetBitmap bitmap ) : ResourceLoader<GameMount>
	{
		protected override object Load() => bitmap.CreateMaterial( Path );
	}

	sealed class WetBitmap( string file, UnrealPackage package, UnrealPackage.Export export ) : ResourceLoader<GameMount>
	{
		readonly CancellationTokenSource lifetime = new();
		UnrealWetTexture definition;

		UnrealWetTexture Definition
		{
			get { lock ( lifetime ) return definition ??= ReadDefinition(); }
		}

		UnrealWetTexture ReadDefinition()
		{
			using var stream = Host.files.OpenRead( file );
			return UnrealWetTexture.Read( stream, package, export );
		}

		public Material CreateMaterial( string path )
		{
			var wet = Definition;
			if ( wet.SourceTexture == 0 )
			{
				if ( wet.FallbackMaterial == 0 || package.ClassName( wet.FallbackMaterial ) != "Texture" ) return null;
				string owner = System.IO.Path.GetFileNameWithoutExtension( file );
				return Material.Load( Host.MaterialUri( package, wet.FallbackMaterial, owner ) )?.CreateCopy( path );
			}

			var texture = Texture.Load( Path );
			if ( texture is not { IsError: false } ) return null;
			var material = CreateLitBitmap( path );
			material.Set( "g_tColor", texture );
			SetSurfaceFlags( material, wet.AlphaTexture ? FrameBufferBlending.AlphaBlend : FrameBufferBlending.Overwrite, false, false );
			return material;
		}

		protected override void Shutdown() => lifetime.Cancel();

		protected override object Load()
		{
			var layers = new List<UnrealWetTexture>();
			var seen = new HashSet<WetBitmap>();
			var current = this;
			while ( seen.Add( current ) )
			{
				var source = current.ReadSource( layers );
				if ( source is WetBitmap next )
				{
					current = next;
					continue;
				}
				if ( source is not BitmapTexture bitmap ) return null;
				if ( layers.Count == 0 ) return bitmap.Build( Path );
				var image = bitmap.Read( topLevelOnly: true );
				if ( image.Format != TextureFormat.P8 ) return null;
				int width = image.Width, height = image.Height;
				int size = checked(width * height);
				var pixels = new uint[size];
				Buffer.BlockCopy( image.Pixels, 0, pixels, 0, image.Pixels.Length );
				var frames = new WaterFrame[layers.Count];
				for ( int i = 0; i < frames.Length; i++ )
				{
					var layer = layers[^(i + 1)];
					if ( layer.Width != width || layer.Height != height ) return null;
					var frame = frames[i] = new WaterFrame( layer, pixels );
					frame.Prime( layer.PrimeCount );
					pixels = frame.Pixels;
				}

				var builder = Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( Path ).WithData( pixels );
				if ( layers[0].MaxFrameRate <= 0 || Application.IsDedicatedServer )
					return builder.WithStaticUsage().Finish();
				var texture = builder.WithDynamicUsage().Finish();
				_ = Animate( new WeakReference<Texture>( texture ), frames, layers[0].MaxFrameRate, lifetime.Token );
				return texture;
			}
			throw new InvalidDataException( "Circular wet texture source." );
		}

		ResourceLoader ReadSource( List<UnrealWetTexture> layers )
		{
			var wet = Definition;
			bool fallback = wet.SourceTexture == 0;
			int reference = fallback ? wet.FallbackMaterial : wet.SourceTexture;
			if ( reference == 0 ) return null;
			if ( !fallback ) layers.Add( wet );
			string type = package.ClassName( reference );
			if ( type is not ("WetTexture" or "Texture") ) return null;
			string owner = System.IO.Path.GetFileNameWithoutExtension( file );
			return Host.GetByPath( Host.BitmapUri( package, reference, owner ) );
		}

		async Task Animate( WeakReference<Texture> target, WaterFrame[] frames, float rate, CancellationToken token )
		{
			try
			{
				// A mounted texture can outlive the scene that first requested it.
				var clock = TaskSource.Create( token );
				float delay = 1 / rate;
				while ( !token.IsCancellationRequested )
				{
					await clock.DelayRealtimeSeconds( delay );
					if ( !target.TryGetTarget( out var texture ) || !texture.IsValid || token.IsCancellationRequested ) return;
					if ( texture.LastUsed > 2 )
					{
						delay = 0.1f;
						continue;
					}
					delay = 1 / rate;
					foreach ( var frame in frames ) frame.Advance();
					texture.Update<uint>( frames[^1].Pixels );
				}
			}
			catch ( OperationCanceledException ) { }
			catch ( Exception e ) { Log.Warning( e, $"Failed to animate {Path}" ); }
		}
	}

	sealed class WaterFrame( UnrealWetTexture settings, uint[] source )
	{
		readonly UnrealWaterSurface water = new( settings );
		readonly byte[] offsets = new byte[source.Length];
		public uint[] Pixels { get; } = new uint[source.Length];

		public void Prime( int ticks )
		{
			for ( int i = 1; i < ticks; i++ ) water.Step();
			if ( ticks > 0 ) Advance();
			else source.CopyTo( Pixels, 0 );
		}

		public void Advance()
		{
			water.Step( offsets );
			int width = settings.Width;
			for ( int row = 0; row < Pixels.Length; row += width )
			for ( int x = 0; x < width; x++ )
				Pixels[row + x] = source[row + ((x + offsets[row + x]) & (width - 1))];
		}
	}
}

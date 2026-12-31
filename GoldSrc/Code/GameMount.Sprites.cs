using System;
using GoldSrc.Bsp;

namespace GoldSrc;

partial class GameMount
{
	readonly Dictionary<string, Lazy<SpriteFile>> _sprites = new( StringComparer.OrdinalIgnoreCase );

	internal SpriteFile GetSprite( string model ) =>
		FindFile( model ) is { } path ? _sprites.GetValueOrDefault( path )?.Value : null;

	protected void MountSprite( MountContext context, string path )
	{
		var sprite = new Lazy<SpriteFile>( () => ReadSprite( path ) );
		_sprites.Add( path, sprite );
		context.Add( ResourceType.Binary, path, new SpriteLoader( sprite ) );
		context.Add( ResourceType.Texture, $"{path}/frame0", new SpriteTextureLoader( sprite, 0 ) );
	}

	SpriteFile ReadSprite( string path )
	{
		try
		{
			using var stream = FileSystem.OpenRead( path );
			return new SpriteFile( stream );
		}
		catch ( Exception e )
		{
			Log.Trace( $"Cannot load sprite '{path}': {e.Message}" );
			return null;
		}
	}

	// Keep the first frame browsable. Resolve the other frames when an effect uses them.
	sealed class SpriteLoader( Lazy<SpriteFile> sprite ) : ResourceLoader<GameMount>
	{
		protected override object Load() => sprite.Value;

		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			type = ResourceType.Texture;
			if ( !name.StartsWith( "frame", StringComparison.OrdinalIgnoreCase ) ||
				!name.EndsWith( ".vtex", StringComparison.OrdinalIgnoreCase ) ||
				!int.TryParse( name.AsSpan( 5, name.Length - 10 ), out var frame ) ||
				frame < 0 || sprite.Value is not { } file || frame >= file.Frames.Count ) return null;

			return new SpriteTextureLoader( sprite, frame );
		}
	}

	sealed class SpriteTextureLoader( Lazy<SpriteFile> sprite, int index ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( sprite.Value is not { } file || index >= file.Frames.Count ) return null;
			var frame = file.Frames[index];
			return Texture.Create( frame.Width, frame.Height, ImageFormat.RGBA8888_LINEAR )
				.WithName( Path ).WithPixelSource( file.PixelSource( frame ) ).WithMips().Finish();
		}
	}
}

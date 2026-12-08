using System;
using Sandbox.Rendering;

namespace GoldSrc;

internal sealed class HudSprites
{
	internal sealed class Image( string atlas, Rect source )
	{
		private Texture _texture;

		internal Vector2 Size => source.Size;

		internal void Draw( Painter painter, Vector2 center, Color color )
		{
			_texture ??= Texture.Load( atlas );
			if ( _texture is not { IsError: false } ) return;
			var topLeft = (center - source.Size * 0.5f).SnapToGrid( 1 );
			using var scope = painter.Scope();
			painter.Clip( new Rect( topLeft, source.Size ) );
			painter.Texture( _texture, new Rect( topLeft - source.Position, _texture.Size ), color, FilterMode.Point );
		}
	}

	private readonly Dictionary<(int Tier, string State), Image> _images = [];

	internal HudSprites( GameMount mount, string className, params string[] names )
	{
		var file = mount.FindFile( $"sprites/{className}.txt" );
		if ( file is null ) return;
		foreach ( var line in mount.FileSystem.ReadAllText( file ).Split( '\n' ) )
		{
			var row = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( row.Length < 7 || !names.Contains( row[0] ) ) continue;
			if ( !int.TryParse( row[1], out var tier ) || !int.TryParse( row[3], out var x ) || !int.TryParse( row[4], out var y )
				|| !int.TryParse( row[5], out var w ) || !int.TryParse( row[6], out var h ) || w <= 0 || h <= 0 ) continue;
			if ( mount.FindFile( $"sprites/{row[2]}.spr" ) is not {} atlas ) continue;
			_images.TryAdd( (tier, row[0]), new Image( $"mount://{mount.Ident}/{atlas}/frame0.vtex", new Rect( x, y, w, h ) ) );
		}
	}

	internal int Tier( Vector2 screen, string name )
	{
		int tier = screen.x > 2560 && screen.y > 1600 ? 2560 : screen.x >= 1280 && screen.y > 720 ? 1280 : screen.x >= 640 ? 640 : 320;
		while ( tier > 320 && Get( tier, name ) is null ) tier /= 2;
		return tier;
	}

	internal Image Get( int tier, string name ) => _images.GetValueOrDefault( (tier, name) );
}

namespace IdTech3.jedi;

/// <summary>Scene thumbnails must not instantiate map geometry, physics or the character test scenes.</summary>
internal static class JediSceneThumbnails
{
	public static Texture Load( JediMount mount, string stem )
	{
		foreach ( var extension in new[] { ".jpg", ".png", ".tga" } )
		{
			var bytes = mount.ReadFile( stem + extension );
			if ( bytes == null )
				continue;
			using var bitmap = Bitmap.CreateFromBytes( bytes );
			if ( bitmap == null )
				continue;
			float scale = MathF.Min( 1, 256f / Math.Max( bitmap.Width, bitmap.Height ) );
			if ( scale >= 1 )
				return bitmap.ToTexture();
			using var small = bitmap.Resize( Math.Max( 1, (int)(bitmap.Width * scale) ), Math.Max( 1, (int)(bitmap.Height * scale) ), true );
			return small.ToTexture();
		}
		// A missing levelshot is not a reason to build an entire map during a bulk thumbnail bake.
		const int size = 32;
		var pixels = new byte[size * size * 4];
		for ( int y = 0; y < size; y++ )
			for ( int x = 0; x < size; x++ )
			{
				int offset = (y * size + x) * 4;
				bool line = x % 8 == 0 || y % 8 == 0;
				pixels[offset] = (byte)(line ? 70 : 25);
				pixels[offset + 1] = (byte)(line ? 95 : 35);
				pixels[offset + 2] = (byte)(line ? 115 : 45);
				pixels[offset + 3] = 255;
			}
		return Texture.Create( size, size ).WithFormat( ImageFormat.RGBA8888 ).WithData( pixels ).Finish();
	}
}

internal abstract class JediPreviewSceneResource : SceneLoader<JediAcademyMount>
{
	protected override Texture GetThumbnail() => JediSceneThumbnails.Load( Host, "models/players/kyle/icon_default" );
}

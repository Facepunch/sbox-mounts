namespace Quake;

internal sealed class SkyboxLoader( string game, string prefix ) : ResourceLoader<GameMount>
{
	private static readonly (string suffix, int face, int rot)[] FaceMap =
	{
		( "rt", 0, -90 ), ( "lf", 1, 90 ),
		( "ft", 2, 180 ), ( "bk", 3, 0 ),
		( "up", 4, -90 ), ( "dn", 5, 0 ),
	};

	protected override object Load()
	{
		byte[] faces = null;
		int size = 0;
		foreach ( var (suffix, face, rotation) in FaceMap )
		{
			var data = Host.GetFileBytes( game, $"{prefix}{suffix}.tga" );
			if ( data is null ) continue;
			using var bitmap = Bitmap.CreateFromTgaBytes( data );
			if ( bitmap is null || bitmap.Width != bitmap.Height || (size != 0 && bitmap.Width != size) ) continue;

			size = bitmap.Width;
			int stride = checked(size * size * 4);
			faces ??= new byte[checked(stride * 6)];
			using var rotated = rotation == 0 ? null : bitmap.Rotate( rotation );
			int offset = face * stride;
			foreach ( var pixel in (rotated ?? bitmap).GetPixels32() )
			{
				faces[offset++] = pixel.r;
				faces[offset++] = pixel.g;
				faces[offset++] = pixel.b;
				faces[offset++] = pixel.a;
			}
		}

		if ( faces is null ) return null;
		var texture = Texture.CreateCube( size, size ).WithFormat( ImageFormat.RGBA8888 ).WithData( faces ).Finish();
		var material = Material.Create( Path, "sky" );
		material.Set( "SkyTexture", texture );
		return material;
	}
}

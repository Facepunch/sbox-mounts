namespace Diesel;

public sealed partial class PaydayMount
{
	internal DecalCatalog DecalCatalog { get; private set; }
	readonly Dictionary<string, Texture> decalTextures = [];
	readonly Dictionary<string, (Color32[] Pixels, int Width, int Height, bool NormalRA)> decalPixels = [];
	readonly Dictionary<string, DecalCatalog.Entry> environmentalDecals = [];
	void IndexEnvironmentalDecal( string config, ulong slot, MaterialDefinition material )
	{
		if ( !material.Template.StartsWith( "decal:" ) || string.IsNullOrEmpty( material.Diffuse ) ) return;
		string name = $"environment/{config}/{slot:x16}";
		environmentalDecals[name] = new( name, material.Diffuse, material.Normal,
			new Vector3( 16, 16, 4 ), new Vector3( 16, 16, 4 ), 0, 0, 0, 0,
			[new Vector4( 0, 0, 1, 1 )], material.Opacity );
	}
	void RegisterDecals( MountContext context )
	{
		DecalCatalog = new DecalCatalog( Database.Find( "decals", "settings/decals" ) );
		foreach ( var (name, entry) in environmentalDecals ) DecalCatalog.Entries.Add( name, entry );
		context.Add( ResourceType.GameResource, "settings/decals.pddecals", new PaydayDecalLibraryLoader() );
		foreach ( var entry in DecalCatalog.Entries.Values )
		{
			for ( int i = 0; i < entry.Rects.Length; i++ )
				context.Add( ResourceType.GameResource, $"decals/{entry.Name}/{i}.decal", new PaydayDecalLoader( entry, i ) );
			var prefab = new PaydayDecalPrefabLoader( entry ); prefab.Tags.Add( "entity" ); prefab.Tags.Add( "decal" );
			context.Add( ResourceType.PrefabFile, $"entities/decals/{entry.Name}.prefab", prefab );
		}
	}
	internal Texture DecalTexture( string path, Vector4 rect, bool normal, string opacity = null )
	{
		string key = $"{path}:{rect}:{normal}:{opacity}";
		if ( decalTextures.TryGetValue( key, out var cached ) ) return cached;
		var source = DecalPixels( path, "texture" );
		var pixels = source.Pixels;
		int x = Math.Clamp( (int)MathF.Round( rect.x * source.Width ), 0, source.Width - 1 );
		int y = Math.Clamp( (int)MathF.Round( rect.y * source.Height ), 0, source.Height - 1 );
		int width = Math.Clamp( (int)MathF.Round( rect.z * source.Width ), 1, source.Width - x );
		int height = Math.Clamp( (int)MathF.Round( rect.w * source.Height ), 1, source.Height - y );
		var output = new Color32[width * height];
		for ( int row = 0; row < height; row++ )
			Array.Copy( pixels, (y + row) * source.Width + x, output, row * width, width );
		if ( !normal && !string.IsNullOrEmpty( opacity ) )
		{
			var mask = DecalPixels( opacity, "opacity" );
			var alpha = mask.Pixels;
			for ( int row = 0; row < height; row++ )
				for ( int col = 0; col < width; col++ )
				{
					int mx = Math.Clamp( (int)((rect.x + (col + .5f) / width * rect.z) * mask.Width), 0, mask.Width - 1 );
					int my = Math.Clamp( (int)((rect.y + (row + .5f) / height * rect.w) * mask.Height), 0, mask.Height - 1 );
					output[row * width + col] = ((Color)output[row * width + col]).WithAlpha( ((Color)alpha[my * mask.Width + mx]).r );
				}
		}
		if ( normal && source.NormalRA )
			for ( int i = 0; i < output.Length; i++ )
			{
				var c = (Color)output[i];
				float nx = c.r * 2 - 1, ny = c.a * 2 - 1;
				output[i] = new Color( c.r, c.a, (MathF.Sqrt( Math.Max( 0, 1 - nx * nx - ny * ny ) ) + 1) * .5f, 1 );
			}
		return decalTextures[key] = Texture.Create( width, height ).WithData( output ).WithMips().Finish();
	}

	/// <summary>Decoded atlas pixels, cached so each atlas variant doesn't decode and read back the whole DDS again.</summary>
	(Color32[] Pixels, int Width, int Height, bool NormalRA) DecalPixels( string path, string kind )
	{
		if ( decalPixels.TryGetValue( path, out var cached ) ) return cached;
		var bytes = Database.Find( "texture", path ) ?? throw new InvalidDataException( $"Missing decal {kind} {path}" );
		using var texture = DieselTextureLoader.LoadDds( bytes );
		return decalPixels[path] = (texture.GetPixels(), texture.Width, texture.Height, DdsTexture.IsNormalRA( bytes ));
	}
}

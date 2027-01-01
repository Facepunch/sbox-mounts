using System.Text;

namespace IdTech3.jedi;

public abstract partial class JediMount
{
	public string[] EffectPaths => FilePaths.Where( p => p.EndsWith( ".efx", StringComparison.Ordinal ) ).OrderBy( p => p, StringComparer.Ordinal ).ToArray();
	private readonly Dictionary<string, JediEffectDefinition> effects = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, Sprite> effectSprites = new( StringComparer.OrdinalIgnoreCase );

	public Texture LoadTexture( string path )
	{
		lock ( gate )
		{
			var resolved = ResolveImage( path );
			if ( resolved == null )
				return null;
			if ( textures.TryGetValue( resolved, out var cached ) )
				return cached;
			using var bitmap = Bitmap.CreateFromBytes( ReadFile( resolved ) );
			if ( bitmap == null )
				throw new InvalidDataException( "Cannot decode " + resolved );
			return textures[resolved] = bitmap.ToTexture();
		}
	}

	public JediEffectDefinition LoadEffect( string name )
	{
		lock ( gate )
		{
			var path = Normalize( name );
			if ( path == null )
				return null;
			if ( !path.StartsWith( "effects/" ) )
				path = "effects/" + path;
			if ( !path.EndsWith( ".efx" ) )
				path += ".efx";
			if ( effects.TryGetValue( path, out var definition ) )
				return definition;
			var bytes = ReadFile( path );
			return effects[path] = bytes == null ? null : JediEffectScript.Parse( Encoding.UTF8.GetString( bytes ), path );
		}
	}

	internal Sprite LoadEffectSprite( string shader )
	{
		lock ( gate )
		{
			if ( effectSprites.TryGetValue( shader, out var sprite ) )
				return sprite;
			var plan = DescribeMaterial( shader );
			var stage = plan.Stage;
			bool animated = stage?.Maps.Count > 1;
			var frames = animated
				? stage.Maps.Select( LoadTexture ).Where( texture => texture != null ).ToArray()
				: [LoadTexture( plan.TexturePath ?? shader )];
			if ( frames.Length == 0 || frames[0] == null )
				return null;
			sprite = Sprite.FromTextures( frames, animated ? Math.Max( stage.AnimFrequency, 1 ) : 10 );
			sprite.Animations[0].LoopMode = Sprite.LoopMode.None;
			return effectSprites[shader] = sprite;
		}
	}
}

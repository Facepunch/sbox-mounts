using PerfectDark.Formats;

namespace PerfectDark;

/// <summary>
/// Materials for the ROM's textures, made once and shared by every model and level that uses them.
///
/// They use the mount's own shader (Assets/shaders/perfectdark.shader), which the install script
/// compiles with s&box's shader compiler: the texture times the colour baked into each vertex,
/// which is how the game lights its levels, with cut-out and see-through modes and no shine.
/// </summary>
internal sealed class MaterialCache( GameMount host )
{
	readonly Dictionary<(int Texture, bool MirrorS, bool MirrorT, Draw Draw), Material> _numbered = new();
	readonly Dictionary<int, (int, int)> _sizes = new();
	readonly object _lock = new();

	/// <summary>Width and height of a numbered texture, or zeroes if there is no such texture.</summary>
	public (int W, int H) Size( int texture )
	{
		lock ( _lock )
		{
			if ( _sizes.TryGetValue( texture, out var size ) ) return size;
			var image = Decode( texture );
			return _sizes[texture] = image is null ? (0, 0) : (image.Width, image.Height);
		}
	}

	/// <summary>A numbered texture's image, or null.</summary>
	public PdImage Image( int texture )
	{
		lock ( _lock ) return Decode( texture );
	}

	PdImage Decode( int texture )
	{
		var textures = host.Textures;
		if ( textures is null || texture < 0 || texture >= textures.Count ) return null;
		try
		{
			return textures.Decode( texture );
		}
		catch ( InvalidDataException )
		{
			return null;
		}
	}

	readonly Dictionary<int, (int, int, int)> _colours = new();

	/// <summary>The one colour that best stands for a numbered texture.</summary>
	public (int R, int G, int B) Colour( int texture )
	{
		lock ( _lock )
		{
			if ( _colours.TryGetValue( texture, out var colour ) ) return colour;
			return _colours[texture] = PdImageOps.Average( Decode( texture ) );
		}
	}

	/// <summary>The material for a numbered texture; -1 gives a plain white one.</summary>
	/// <summary>How a material draws: solid, cut out by its texture's alpha, or blended by texture and vertex alpha.</summary>
	public enum Draw { Solid, CutOut, Blend }

	public Material Numbered( int texture, bool mirrorS, bool mirrorT, Draw draw )
	{
		lock ( _lock )
		{
			var key = (texture, mirrorS, mirrorT, draw);
			if ( _numbered.TryGetValue( key, out var material ) ) return material;

			string name = $"{host.Ident}/materials/{(texture < 0 ? "plain" : texture.ToString( "x4" ))}{(mirrorS ? "_ms" : "")}{(mirrorT ? "_mt" : "")}{draw switch { Draw.Blend => "_t", Draw.CutOut => "_c", _ => "" }}";
			return _numbered[key] = Create( name, Decode( texture ), mirrorS, mirrorT, draw );
		}
	}

	/// <summary>A material for an image that belongs to one model. Not shared.</summary>
	public Material Create( string name, PdImage image, bool mirrorS, bool mirrorT, Draw draw )
	{
		var texture = Texture.White;
		bool cutOut = false;

		if ( image is not null )
		{
			image = PdImageOps.Mirror( image, mirrorS, mirrorT );
			// A cut-out only cuts where its texture has alpha; an intensity texture's alpha (its
			// brightness) only counts when blended, as for glows and smoke.
			bool intensity = image.Format is PdTexFormat.I4 or PdTexFormat.I8;
			cutOut = draw == Draw.CutOut && image.HasAlpha && !intensity;
			texture = Texture.Create( image.Width, image.Height )
				.WithName( name + ".vtex" )
				.WithData( image.Rgba )
				.WithMips()
				.Finish();
		}

		// The mount's own shader: texture times the lighting baked into each vertex, with nothing
		// shiny. s&box's stock vertex-colour shader makes every surface mirror-smooth.
		var material = Material.Create( name + ".vmat", "shaders/perfectdark.shader" );
		// See-through surfaces blend by texture alpha times vertex alpha whatever their texture:
		// glass is often untextured, its alpha in its vertices or the level's env colour.
		if ( draw == Draw.Blend ) material.SetFeature( "F_USE_TRANSLUCENT", 1 );
		else if ( cutOut ) material.SetFeature( "F_USE_ALPHA_TEST", 1 );
		if ( !material.Set( "Color", texture ) ) material.Set( "g_tColor", texture );

		return material;
	}
}

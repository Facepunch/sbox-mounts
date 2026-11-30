namespace CreationEngine.Formats;

public enum NifBlend { Opaque, Translucent, Additive, Multiply }

/// <summary>
/// What a shape looks like, wherever the game keeps that. Games add whatever else their shaders need.
/// </summary>
public abstract record SurfaceMaterial
{
	/// <summary>An unlit effect, rather than a lit surface.</summary>
	public bool IsEffect { get; init; }

	/// <summary>Water, whose looks are up to the form that it's placed with.</summary>
	public bool IsWater { get; init; }

	public Vector2 UvOffset { get; init; }
	public Vector2 UvScale { get; init; } = new( 1, 1 );
	public float Alpha { get; init; } = 1;

	/// <summary>Whether its textures don't repeat. Only grass goes by this so far.</summary>
	public bool ClampsTexCoords { get; init; }

	public NifBlend Blend { get; init; }
	public bool AlphaTest { get; init; }
	public float AlphaThreshold { get; init; }

	/// <summary>What keeps changing, in place of the values above.</summary>
	public IReadOnlyList<NifTrack> Tracks { get; init; } = [];

	/// <summary>The paths of its textures, as they're stored. Some may be null.</summary>
	public abstract IEnumerable<string> Textures { get; }

	public abstract bool DoubleSided { get; }
	public abstract bool IsDecal { get; }

	/// <summary>Whether the colors of vertices are part of it.</summary>
	public abstract bool HasVertexColors { get; }

	/// <summary>Whether the alpha of vertices is part of it.</summary>
	public abstract bool HasVertexAlpha { get; }

	/// <summary>Whether there's nothing to see at any time.</summary>
	public virtual bool IsInvisible => false;

	/// <summary>Whether it hides what's behind it.</summary>
	public virtual bool IsSolid => Blend == NifBlend.Opaque && !IsEffect;

	/// <summary>Whether the texture coordinates are left for the shader to transform.</summary>
	public bool MovesTexCoords => Tracks.Any( x => x.Channel is NifChannel.OffsetU or NifChannel.OffsetV or NifChannel.ScaleU or NifChannel.ScaleV );

	public bool IsAnimated( NifChannel channel ) => Tracks.Any( x => x.Channel == channel );

	/// <summary>
	/// This with what a shape's alpha property adds to it, and with what animates its properties.
	/// </summary>
	/// <param name="file">The file they're in.</param>
	/// <param name="shape">The shape that has them.</param>
	/// <param name="controller">The first controller of its shader property.</param>
	protected SurfaceMaterial WithProperties( NifFile file, NifShape shape, int controller )
	{
		var material = this;
		int alphaController = -1;
		if ( file.TypeOf( shape.AlphaProperty ) == "NiAlphaProperty" )
		{
			var reader = file.Open( shape.AlphaProperty );
			alphaController = ReadObject( ref reader );
			int flags = reader.UInt16();
			int threshold = reader.Byte();
			material = material with
			{
				Blend = (flags & 1) != 0 ? BlendFor( flags >> 1 & 15, flags >> 5 & 15 ) : NifBlend.Opaque,
				AlphaTest = (flags & 1 << 9) != 0 && (flags >> 10 & 7) is 4 or 6, // greater, or greater or equal
				AlphaThreshold = threshold / 255f
			};
		}

		if ( !file.IsBlock( controller ) && !file.IsBlock( alphaController ) )
			return material;

		var animation = new NifAnimation( file );
		animation.Add( shape.ShaderProperty, controller );
		animation.Add( shape.AlphaProperty, alphaController );
		return material.Animate( animation.Tracks.Values );
	}

	SurfaceMaterial Animate( IReadOnlyCollection<NifTrack> tracks )
	{
		var material = this;
		foreach ( var track in tracks.Where( x => x.Samples.Length == 1 ) )
			material = material.WithValue( track.Channel, track.Samples[0] );

		var moving = tracks.Where( x => x.Samples.Length > 1 && material.Uses( x.Channel ) ).ToArray();
		return moving.Length > 0 ? material with { Tracks = moving } : material;
	}

	/// <summary>This with another value for what a channel changes.</summary>
	protected virtual SurfaceMaterial WithValue( NifChannel channel, Vector3 value ) => channel switch
	{
		NifChannel.OffsetU => this with { UvOffset = new( value.x, UvOffset.y ) },
		NifChannel.OffsetV => this with { UvOffset = new( UvOffset.x, value.x ) },
		NifChannel.ScaleU => this with { UvScale = new( value.x, UvScale.y ) },
		NifChannel.ScaleV => this with { UvScale = new( UvScale.x, value.x ) },
		NifChannel.Alpha => this with { Alpha = value.x },
		NifChannel.AlphaThreshold => this with { AlphaThreshold = value.x },
		_ => this
	};

	/// <summary>Whether a channel makes any difference to how this looks.</summary>
	protected virtual bool Uses( NifChannel channel ) => channel != NifChannel.AlphaThreshold || AlphaTest;

	static NifBlend BlendFor( int source, int destination )
	{
		const int one = 0, zero = 1, sourceColor = 2, destinationColor = 4;
		if ( destination == one ) return NifBlend.Additive;
		if ( destination == sourceColor || source == destinationColor && destination == zero ) return NifBlend.Multiply;
		return destination == zero ? NifBlend.Opaque : NifBlend.Translucent;
	}

	/// <summary>Gives back its controller.</summary>
	protected static int ReadObject( ref NifReader reader )
	{
		reader.Int32(); // name
		reader.Refs(); // extra data
		return reader.Int32();
	}
}

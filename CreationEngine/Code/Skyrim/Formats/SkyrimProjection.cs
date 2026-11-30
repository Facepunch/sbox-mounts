namespace CreationEngine.Formats;

/// <summary>
/// What's on top of everything that's placed as a form, such as snow. It's seen from straight above, unless it has a
/// <see cref="Cover"/>.
/// </summary>
/// <param name="Noise">How much noise there is in where it starts.</param>
/// <param name="Threshold">How far up a surface has to face to be covered, as the cosine of the angle.</param>
/// <param name="Scale">How many times its noise repeats in each of the game's units.</param>
/// <param name="Color">What its texture is multiplied by, in gamma space.</param>
public sealed record SkyrimProjection( float Noise, float Threshold, float Scale, Color Color )
{
	/// <summary>All of them have the same textures, but for covers.</summary>
	public const string ColorTexture = "textures/effects/projecteddiffuse.dds", NoiseTexture = "textures/effects/projectednoise.dds";

	/// <summary>What it's made of, or null if it only changes the color of what's underneath.</summary>
	public SkyrimCover Cover { get; init; }

	public IEnumerable<string> Textures => [Cover is null ? ColorTexture : Cover.Material?.Color, NoiseTexture];

	/// <summary>
	/// Read a material object form, which is null if there's nothing to see of it.
	/// </summary>
	/// <param name="fields">The form's fields.</param>
	/// <param name="maxAngle">How far from straight up what's covered can face, in degrees.</param>
	public static SkyrimProjection Read( List<PluginField> fields, float maxAngle )
	{
		const int size = 48;
		const uint singlePass = 1;
		var data = fields.FirstOrDefault( x => x.Type == "DATA" );
		if ( data.Type is null || data.Data.Length < size || data.Single( 8 ) == 0 )
			return null;

		float falloffScale = data.Single(), falloffBias = data.Single( 4 );
		float limit = MathF.Cos( maxAngle.DegreeToRadian() );
		SkyrimCover cover = null;
		if ( (data.UInt32( 44 ) & singlePass) == 0 )
		{
			// The game draws the surface again with another material.
			const float minLimit = 0.01f, minScale = 0.0001f;
			if ( fields.FirstOrDefault( x => x.Type == "MODL" ) is not { Type: not null } model || data.Single( 12 ) == 0 )
				return null;
			if ( MathF.Abs( limit ) <= minLimit )
				limit = 0;
			cover = new SkyrimCover( model.MeshPath(), -data.Vector3( 16 ).Normal, Math.Max( 1 / data.Single( 12 ), minScale ), data.Single( 28 ) );
		}

		var color = new Color( data.Single( 32 ), data.Single( 36 ), data.Single( 40 ) );
		return new SkyrimProjection( (1 - limit) * falloffScale, (1 - limit) * falloffBias + limit, 1 / data.Single( 8 ), color ) { Cover = cover };
	}
}

/// <summary>
/// A material of its own that covers what faces some way. Where it does, nothing is left of what's underneath but for the
/// relief of its normals.
/// </summary>
/// <param name="Model">The normalized path of the NIF that has the material.</param>
/// <param name="Direction">What it covers faces this way, in the game's space.</param>
/// <param name="Scale">How many times its texture repeats in each of the game's units.</param>
/// <param name="Relief">How much there is of the normals underneath.</param>
public sealed record SkyrimCover( string Model, Vector3 Direction, float Scale, float Relief )
{
	/// <summary>The material, once it's been read.</summary>
	public SkyrimMaterial Material { get; init; }

	/// <summary>Which ways its texture goes, in the game's space.</summary>
	public (Vector3 U, Vector3 V) Axes
	{
		get
		{
			var (x, y, z) = (MathF.Abs( Direction.x ), MathF.Abs( Direction.y ), MathF.Abs( Direction.z ));
			Vector3 side;
			if ( x <= y && x <= z )
				side = new( 0, -Direction.z, Direction.y );
			else if ( y <= x && y <= z )
				side = new( -Direction.z, 0, Direction.x );
			else
				side = new( -Direction.y, Direction.x, 0 );

			var v = Vector3.Cross( side, Direction ).Normal;
			return (Vector3.Cross( v, Direction ).Normal, v);
		}
	}
}

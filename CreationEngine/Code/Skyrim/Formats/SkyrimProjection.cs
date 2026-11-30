namespace CreationEngine.Formats;

/// <summary>
/// What's on top of everything that's placed as a form, such as snow. It's seen from straight above.
/// </summary>
/// <param name="Noise">How much noise there is in where it starts.</param>
/// <param name="Threshold">How far up a surface has to face to be covered, as the cosine of the angle.</param>
/// <param name="Scale">How many times its noise repeats in each of the game's units.</param>
/// <param name="Color">What its texture is multiplied by, in gamma space.</param>
public sealed record SkyrimProjection( float Noise, float Threshold, float Scale, Color Color )
{
	/// <summary>All of them have the same textures.</summary>
	public const string ColorTexture = "textures/effects/projecteddiffuse.dds", NoiseTexture = "textures/effects/projectednoise.dds";

	public static IEnumerable<string> Textures => [ColorTexture, NoiseTexture];

	/// <summary>
	/// Read a material object form, which is null if it's something that the game draws a second time instead.
	/// </summary>
	/// <param name="fields">The form's fields.</param>
	/// <param name="maxAngle">How far from straight up what's covered can face, in degrees.</param>
	public static SkyrimProjection Read( List<PluginField> fields, float maxAngle )
	{
		const int size = 48;
		const uint singlePass = 1;
		var data = fields.FirstOrDefault( x => x.Type == "DATA" );
		if ( data.Type is null || data.Data.Length < size || (data.UInt32( 44 ) & singlePass) == 0 || data.Single( 8 ) == 0 )
			return null;

		float falloffScale = data.Single(), falloffBias = data.Single( 4 );
		float limit = MathF.Cos( maxAngle.DegreeToRadian() );
		return new SkyrimProjection( (1 - limit) * falloffScale, (1 - limit) * falloffBias + limit, 1 / data.Single( 8 ), new Color( data.Single( 32 ), data.Single( 36 ), data.Single( 40 ) ) );
	}
}

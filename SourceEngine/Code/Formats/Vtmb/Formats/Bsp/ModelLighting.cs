using System;
using static Source1.Vtmb.BspWorldLightType;

namespace Source1.Vtmb;

/// <summary>Retail model-lighting math for <see cref="BspWorldLight"/>: falloff, cone, reach and the ambient sample directions.</summary>
internal static class ModelLighting
{
	/// <summary>The ambient cube's faces in Source order: +X, -X, +Y, -Y, +Z, -Z.</summary>
	internal static readonly Vector3[] Axes = [new( 1, 0, 0 ), new( -1, 0, 0 ), new( 0, 1, 0 ), new( 0, -1, 0 ), new( 0, 0, 1 ), new( 0, 0, -1 )];

	/// <summary><c>s_raddir</c>: the 162 vertex normals <c>ComputeAmbientFromSphericalSamples</c> traces along.</summary>
	internal static readonly Vector3[] AmbientDirections = [new( -0.525731f, 0, 0.850651f ), new( -0.442863f, 0.238856f, 0.864188f ), new( -0.295242f, 0, 0.955423f ), new( -0.309017f, 0.5f, 0.809017f ), new( -0.162460f, 0.262866f, 0.951056f ), new( 0, 0, 1 ), new( 0, 0.850651f, 0.525731f ), new( -0.147621f, 0.716567f, 0.681718f ), new( 0.147621f, 0.716567f, 0.681718f ), new( 0, 0.525731f, 0.850651f ), new( 0.309017f, 0.5f, 0.809017f ), new( 0.525731f, 0, 0.850651f ), new( 0.295242f, 0, 0.955423f ), new( 0.442863f, 0.238856f, 0.864188f ), new( 0.162460f, 0.262866f, 0.951056f ), new( -0.681718f, 0.147621f, 0.716567f ), new( -0.809017f, 0.309017f, 0.5f ), new( -0.587785f, 0.425325f, 0.688191f ), new( -0.850651f, 0.525731f, 0 ), new( -0.864188f, 0.442863f, 0.238856f ), new( -0.716567f, 0.681718f, 0.147621f ), new( -0.688191f, 0.587785f, 0.425325f ), new( -0.5f, 0.809017f, 0.309017f ), new( -0.238856f, 0.864188f, 0.442863f ), new( -0.425325f, 0.688191f, 0.587785f ), new( -0.716567f, 0.681718f, -0.147621f ), new( -0.5f, 0.809017f, -0.309017f ), new( -0.525731f, 0.850651f, 0 ), new( 0, 0.850651f, -0.525731f ), new( -0.238856f, 0.864188f, -0.442863f ), new( 0, 0.955423f, -0.295242f ), new( -0.262866f, 0.951056f, -0.162460f ), new( 0, 1, 0 ), new( 0, 0.955423f, 0.295242f ), new( -0.262866f, 0.951056f, 0.162460f ), new( 0.238856f, 0.864188f, 0.442863f ), new( 0.262866f, 0.951056f, 0.162460f ), new( 0.5f, 0.809017f, 0.309017f ), new( 0.238856f, 0.864188f, -0.442863f ), new( 0.262866f, 0.951056f, -0.162460f ), new( 0.5f, 0.809017f, -0.309017f ), new( 0.850651f, 0.525731f, 0 ), new( 0.716567f, 0.681718f, 0.147621f ), new( 0.716567f, 0.681718f, -0.147621f ), new( 0.525731f, 0.850651f, 0 ), new( 0.425325f, 0.688191f, 0.587785f ), new( 0.864188f, 0.442863f, 0.238856f ), new( 0.688191f, 0.587785f, 0.425325f ), new( 0.809017f, 0.309017f, 0.5f ), new( 0.681718f, 0.147621f, 0.716567f ), new( 0.587785f, 0.425325f, 0.688191f ), new( 0.955423f, 0.295242f, 0 ), new( 1, 0, 0 ), new( 0.951056f, 0.162460f, 0.262866f ), new( 0.850651f, -0.525731f, 0 ), new( 0.955423f, -0.295242f, 0 ), new( 0.864188f, -0.442863f, 0.238856f ), new( 0.951056f, -0.162460f, 0.262866f ), new( 0.809017f, -0.309017f, 0.5f ), new( 0.681718f, -0.147621f, 0.716567f ), new( 0.850651f, 0, 0.525731f ), new( 0.864188f, 0.442863f, -0.238856f ), new( 0.809017f, 0.309017f, -0.5f ), new( 0.951056f, 0.162460f, -0.262866f ), new( 0.525731f, 0, -0.850651f ), new( 0.681718f, 0.147621f, -0.716567f ), new( 0.681718f, -0.147621f, -0.716567f ), new( 0.850651f, 0, -0.525731f ), new( 0.809017f, -0.309017f, -0.5f ), new( 0.864188f, -0.442863f, -0.238856f ), new( 0.951056f, -0.162460f, -0.262866f ), new( 0.147621f, 0.716567f, -0.681718f ), new( 0.309017f, 0.5f, -0.809017f ), new( 0.425325f, 0.688191f, -0.587785f ), new( 0.442863f, 0.238856f, -0.864188f ), new( 0.587785f, 0.425325f, -0.688191f ), new( 0.688191f, 0.587785f, -0.425325f ), new( -0.147621f, 0.716567f, -0.681718f ), new( -0.309017f, 0.5f, -0.809017f ), new( 0, 0.525731f, -0.850651f ), new( -0.525731f, 0, -0.850651f ), new( -0.442863f, 0.238856f, -0.864188f ), new( -0.295242f, 0, -0.955423f ), new( -0.162460f, 0.262866f, -0.951056f ), new( 0, 0, -1 ), new( 0.295242f, 0, -0.955423f ), new( 0.162460f, 0.262866f, -0.951056f ), new( -0.442863f, -0.238856f, -0.864188f ), new( -0.309017f, -0.5f, -0.809017f ), new( -0.162460f, -0.262866f, -0.951056f ), new( 0, -0.850651f, -0.525731f ), new( -0.147621f, -0.716567f, -0.681718f ), new( 0.147621f, -0.716567f, -0.681718f ), new( 0, -0.525731f, -0.850651f ), new( 0.309017f, -0.5f, -0.809017f ), new( 0.442863f, -0.238856f, -0.864188f ), new( 0.162460f, -0.262866f, -0.951056f ), new( 0.238856f, -0.864188f, -0.442863f ), new( 0.5f, -0.809017f, -0.309017f ), new( 0.425325f, -0.688191f, -0.587785f ), new( 0.716567f, -0.681718f, -0.147621f ), new( 0.688191f, -0.587785f, -0.425325f ), new( 0.587785f, -0.425325f, -0.688191f ), new( 0, -0.955423f, -0.295242f ), new( 0, -1, 0 ), new( 0.262866f, -0.951056f, -0.162460f ), new( 0, -0.850651f, 0.525731f ), new( 0, -0.955423f, 0.295242f ), new( 0.238856f, -0.864188f, 0.442863f ), new( 0.262866f, -0.951056f, 0.162460f ), new( 0.5f, -0.809017f, 0.309017f ), new( 0.716567f, -0.681718f, 0.147621f ), new( 0.525731f, -0.850651f, 0 ), new( -0.238856f, -0.864188f, -0.442863f ), new( -0.5f, -0.809017f, -0.309017f ), new( -0.262866f, -0.951056f, -0.162460f ), new( -0.850651f, -0.525731f, 0 ), new( -0.716567f, -0.681718f, -0.147621f ), new( -0.716567f, -0.681718f, 0.147621f ), new( -0.525731f, -0.850651f, 0 ), new( -0.5f, -0.809017f, 0.309017f ), new( -0.238856f, -0.864188f, 0.442863f ), new( -0.262866f, -0.951056f, 0.162460f ), new( -0.864188f, -0.442863f, 0.238856f ), new( -0.809017f, -0.309017f, 0.5f ), new( -0.688191f, -0.587785f, 0.425325f ), new( -0.681718f, -0.147621f, 0.716567f ), new( -0.442863f, -0.238856f, 0.864188f ), new( -0.587785f, -0.425325f, 0.688191f ), new( -0.309017f, -0.5f, 0.809017f ), new( -0.147621f, -0.716567f, 0.681718f ), new( -0.425325f, -0.688191f, 0.587785f ), new( -0.162460f, -0.262866f, 0.951056f ), new( 0.442863f, -0.238856f, 0.864188f ), new( 0.162460f, -0.262866f, 0.951056f ), new( 0.309017f, -0.5f, 0.809017f ), new( 0.147621f, -0.716567f, 0.681718f ), new( 0, -0.525731f, 0.850651f ), new( 0.425325f, -0.688191f, 0.587785f ), new( 0.587785f, -0.425325f, 0.688191f ), new( 0.688191f, -0.587785f, 0.425325f ), new( -0.955423f, 0.295242f, 0 ), new( -0.951056f, 0.162460f, 0.262866f ), new( -1, 0, 0 ), new( -0.850651f, 0, 0.525731f ), new( -0.955423f, -0.295242f, 0 ), new( -0.951056f, -0.162460f, 0.262866f ), new( -0.864188f, 0.442863f, -0.238856f ), new( -0.951056f, 0.162460f, -0.262866f ), new( -0.809017f, 0.309017f, -0.5f ), new( -0.864188f, -0.442863f, -0.238856f ), new( -0.951056f, -0.162460f, -0.262866f ), new( -0.809017f, -0.309017f, -0.5f ), new( -0.681718f, 0.147621f, -0.716567f ), new( -0.681718f, -0.147621f, -0.716567f ), new( -0.850651f, 0, -0.525731f ), new( -0.688191f, 0.587785f, -0.425325f ), new( -0.587785f, 0.425325f, -0.688191f ), new( -0.425325f, 0.688191f, -0.587785f ), new( -0.425325f, -0.688191f, -0.587785f ), new( -0.587785f, -0.425325f, -0.688191f ), new( -0.688191f, -0.587785f, -0.425325f )];

	internal static readonly Vector3 Luminance = new( 0.299f, 0.587f, 0.114f );

	/// <summary>One over the light's attenuation at <paramref name="position"/>.</summary>
	internal static float Falloff( in BspWorldLight light, Vector3 position )
	{
		float squared = (light.Origin - position).LengthSquared;
		if ( light.Type == SkyLight )
			return 1;
		if ( light.Type == BspWorldLightType.Surface )
			return 1 / Math.Max( 1, squared );
		if ( light.Type == QuakeLight )
			return Math.Max( 0, light.Linear - MathF.Sqrt( squared ) );
		// A probe can coincide with a point light. Use a one-unit minimum distance for attenuation.
		squared = Math.Max( 1, squared );
		float attenuation = light.Constant + light.Linear * MathF.Sqrt( squared ) + light.Quadratic * squared;
		return attenuation > 0 ? 1 / attenuation : 0;
	}

	/// <summary>The spot cone (<c>stopdot</c> inner, <c>stopdot2</c> outer) or surface-light facing toward <paramref name="direction"/>.</summary>
	internal static float Angular( in BspWorldLight light, Vector3 direction )
	{
		float dot = -Vector3.Dot( direction, light.Normal );
		if ( light.Type == BspWorldLightType.Surface )
			return dot > 0.01f ? dot : 0;
		if ( light.Type != Spotlight )
			return 1;
		if ( dot <= light.StopDot2 )
			return 0;
		if ( dot >= light.StopDot )
			return 1;
		return MathF.Pow( (dot - light.StopDot2) / (light.StopDot - light.StopDot2), light.Exponent );
	}

	/// <summary>The authored radius, or where the light drops below a 0.03 step when it has none.</summary>
	internal static float Radius( in BspWorldLight light )
	{
		if ( light.Radius > 0 )
			return light.Radius;
		float intensity = light.Intensity.Length / 0.03f;
		float discriminant = light.Linear * light.Linear - 4 * light.Quadratic * (light.Constant - intensity);
		return light.Quadratic == 0
			? light.Linear == 0 ? 2000 : (intensity - light.Constant) / light.Linear
			: discriminant < 0 ? 2000 : Math.Max( 0, (-light.Linear + MathF.Sqrt( discriminant )) / (2 * light.Quadratic) );
	}

	/// <summary>Whether the light reaches the 8x8x16 light-cache bucket that holds <paramref name="origin"/>.</summary>
	internal static bool TouchesLightingBucket( in BspWorldLight light, Vector3 origin )
	{
		if ( light.Type is SkyLight or QuakeLight )
			return true;
		var min = new Vector3( Minimum( origin.x, 8 ), Minimum( origin.y, 8 ), Minimum( origin.z, 16 ) );
		var max = min + new Vector3( 8, 8, 16 );
		float radius = Radius( light );
		if ( light.Type is Point or Spotlight && (light.Origin - Vector3.Clamp( light.Origin, min, max )).LengthSquared > radius * radius )
			return false;
		if ( light.Type == Point )
			return true;
		var delta = origin - light.Origin;
		float bucket = (max - origin).Length;
		if ( delta.Length > bucket + radius )
			return false;
		float cosine = light.Type == BspWorldLightType.Surface ? 0 : light.StopDot2;
		float sine = MathF.Sqrt( Math.Max( 0, 1 - cosine * cosine ) );
		var extended = delta + light.Normal * (bucket / Math.Max( sine, float.Epsilon ));
		float projection = Vector3.Dot( extended, light.Normal );
		if ( projection < 0 || projection * projection < extended.LengthSquared * cosine * cosine )
			return false;
		projection = Vector3.Dot( delta, light.Normal );
		return projection >= 0 || delta.LengthSquared <= bucket * bucket;
		static float Minimum( float value, int size ) => value >= 0 ? (int)value / size * size : -((int)Math.Abs( value ) / size + 1) * size;
	}
}

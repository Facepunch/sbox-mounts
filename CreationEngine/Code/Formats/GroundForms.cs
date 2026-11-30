namespace CreationEngine.Formats;

/// <summary>
/// What a part of the land is covered by.
/// </summary>
/// <param name="Color">Its color texture.</param>
/// <param name="Normal">Its normal texture.</param>
/// <param name="Glossiness">How sharp its highlights are.</param>
/// <param name="Material">The editor ID of what it's made of.</param>
/// <param name="Grasses">The grass forms that grow on it.</param>
public sealed record LandTexture( string Color, string Normal, float Glossiness, string Material, IReadOnlyList<uint> Grasses );

/// <summary>
/// A kind of grass.
/// </summary>
/// <param name="Model">Normalized path of its NIF.</param>
/// <param name="Density">How much of it there is, from 0 to 100.</param>
/// <param name="MinSlope">The least slope that it grows on, in degrees.</param>
/// <param name="MaxSlope">The most slope that it grows on, in degrees.</param>
/// <param name="WaterDistance">How far it has to be from the water.</param>
/// <param name="WaterRule">Which side of the water that's on.</param>
/// <param name="HeightRange">How much its height varies.</param>
/// <param name="ColorRange">How much darker it can be.</param>
/// <param name="WavePeriod">How slow it waves.</param>
public sealed record GrassForm( string Model, int Density, float MinSlope, float MaxSlope, float WaterDistance, GrassForm.Water WaterRule,
	float HeightRange, float ColorRange, float WavePeriod, GrassForm.GrassFlags Flags )
{
	public enum Water : uint
	{
		AboveAtLeast, AboveAtMost, BelowAtLeast, BelowAtMost, EitherAtLeast, EitherAtMost, EitherAtMostAbove, EitherAtMostBelow
	}

	[Flags]
	public enum GrassFlags : byte
	{
		VertexLighting = 1 << 0,
		UniformScaling = 1 << 1,
		FitToSlope = 1 << 2,
	}

	/// <summary>Whether it grows on ground that's at a height.</summary>
	/// <param name="height">The height of the ground.</param>
	/// <param name="water">The height of the water, or null if there is none.</param>
	public bool GrowsAt( float height, float? water )
	{
		float above = water is { } surface ? height - surface : float.MaxValue;
		return WaterRule switch
		{
			Water.AboveAtLeast => above >= WaterDistance,
			Water.AboveAtMost => above >= 0 && above <= WaterDistance,
			Water.BelowAtLeast => -above >= WaterDistance,
			Water.BelowAtMost => above <= 0 && -above <= WaterDistance,
			Water.EitherAtLeast => MathF.Abs( above ) >= WaterDistance,
			Water.EitherAtMostAbove => above <= WaterDistance,
			Water.EitherAtMostBelow => above >= -WaterDistance,
			_ => MathF.Abs( above ) <= WaterDistance
		};
	}
}

/// <summary>
/// How water looks. Colors are as they're stored, in gamma space.
/// </summary>
/// <param name="Shallow">The color where it's shallow.</param>
/// <param name="Deep">The color where it's deep.</param>
/// <param name="FogNear">How deep the deep color starts.</param>
/// <param name="FogFar">How deep there's only the deep color.</param>
public sealed record WaterForm( Color32 Shallow, Color32 Deep, float FogNear, float FogFar )
{
	/// <summary>How quickly what's behind is hidden, from 0 to 1. At the far depth, there's nothing left of it either way.</summary>
	public float FogAmount { get; init; } = 1;

	/// <summary>The fog below the surface: near, far, and how much it hides.</summary>
	public Vector3 UnderwaterFog { get; init; }

	/// <summary>The color of what it reflects, besides what's there.</summary>
	public Color32 Reflection { get; init; }

	/// <summary>How much of what it reflects is what's there.</summary>
	public float Reflectivity { get; init; }

	/// <summary>How much of the ripples' strength reflections have.</summary>
	public float ReflectionMagnitude { get; init; }

	/// <summary>How much it reflects when looking straight down.</summary>
	public float Fresnel { get; init; }

	/// <summary>How far away it starts to reflect more than that, in the game's units.</summary>
	public float ReflectionDistance { get; init; }

	/// <summary>How far what's below is moved by ripples, in the game's units.</summary>
	public float RefractionMagnitude { get; init; }

	/// <summary>How sharp the sun is on it, and how bright.</summary>
	public float SunPower { get; init; }
	public float SunMagnitude { get; init; }

	/// <summary>How sharp the sparkles on ripples are, and how bright.</summary>
	public float SparklePower { get; init; }
	public float SparkleMagnitude { get; init; }

	/// <summary>How much less there is of reflections, refraction, ripples and highlights where it's shallow.</summary>
	public Vector4 DepthControl { get; init; }

	/// <summary>The normal map of its ripples.</summary>
	public string Ripples { get; init; }

	/// <summary>The size in the game's units, the strength, and how far the texture goes in a second for each layer of ripples.</summary>
	public Vector3 RippleSizes { get; init; }
	public Vector3 RippleStrengths { get; init; }
	public IReadOnlyList<Vector2> RippleSpeeds { get; init; } = [];
}

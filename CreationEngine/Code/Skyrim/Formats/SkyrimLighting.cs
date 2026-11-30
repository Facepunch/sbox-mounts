namespace CreationEngine.Formats;

/// <summary>
/// The light and fog in a cell that don't come from anything placed in it. Colors are as they're stored, in gamma space.
/// </summary>
public sealed record CellLighting
{
	/// <summary>What a cell takes from its lighting template instead.</summary>
	[Flags]
	public enum Inherit : uint
	{
		Ambient = 1u << 0,
		DirectionalColor = 1u << 1,
		FogColor = 1u << 2,
		FogNear = 1u << 3,
		FogFar = 1u << 4,
		DirectionalRotation = 1u << 5,
		DirectionalFade = 1u << 6,
		FogPower = 1u << 8,
		FogMax = 1u << 9,
	}

	/// <summary>
	/// The ambient light that travels along +X, -X, +Y, -Y, +Z and -Z.
	/// </summary>
	public required IReadOnlyList<Color32> Ambient { get; init; }

	public Color32 DirectionalColor { get; init; }

	/// <summary>The directional light's turn around Z, then its tilt down, in degrees.</summary>
	public (int Turn, int Tilt) DirectionalRotation { get; init; }

	/// <summary>What the directional light's color is multiplied by.</summary>
	public float DirectionalFade { get; init; }

	public Color32 FogNearColor { get; init; }
	public Color32 FogFarColor { get; init; }

	/// <summary>How far away the fog starts.</summary>
	public float FogNear { get; init; }

	/// <summary>How far away the fog is at its most.</summary>
	public float FogFar { get; init; }

	/// <summary>The power of the fog's curve between those.</summary>
	public float FogPower { get; init; }

	/// <summary>How much the fog can cover.</summary>
	public float FogMax { get; init; }

	public Inherit Inherits { get; init; }

	/// <remarks>There's also a flat ambient color, but the game doesn't light anything with it.</remarks>
	/// <param name="data">The XCLL of a cell, or the DATA of a lighting template.</param>
	/// <param name="ambient">Directional ambient colors, which templates store apart from the rest.</param>
	public static CellLighting Read( PluginField data, PluginField? ambient )
	{
		const int ambientOffset = 40, fogFarOffset = 72, inheritOffset = 88, directions = 6;

		var colors = new Color32[directions];
		for ( int i = 0; i < directions; i++ )
			colors[i] = ambient is { } field ? field.Color( i * 4 ) : data.Color( ambientOffset + i * 4 );

		// Some templates end before these.
		bool hasFogFar = data.Data.Length >= fogFarOffset + 8;
		return new CellLighting
		{
			Ambient = colors,
			DirectionalColor = data.Color( 4 ),
			DirectionalRotation = (data.Int32( 20 ), data.Int32( 24 )),
			DirectionalFade = data.Single( 28 ),
			FogNearColor = data.Color( 8 ),
			FogFarColor = data.Color( hasFogFar ? fogFarOffset : 8 ),
			FogNear = data.Single( 12 ),
			FogFar = data.Single( 16 ),
			FogPower = data.Single( 36 ),
			FogMax = hasFogFar ? data.Single( fogFarOffset + 4 ) : 1,
			Inherits = data.Data.Length >= inheritOffset + 4 ? (Inherit)data.UInt32( inheritOffset ) : default
		};
	}

	/// <summary>
	/// This with what it inherits from a template.
	/// </summary>
	public CellLighting InheritFrom( CellLighting template ) => this with
	{
		Ambient = (Inherits & Inherit.Ambient) != 0 ? template.Ambient : Ambient,
		DirectionalColor = (Inherits & Inherit.DirectionalColor) != 0 ? template.DirectionalColor : DirectionalColor,
		DirectionalRotation = (Inherits & Inherit.DirectionalRotation) != 0 ? template.DirectionalRotation : DirectionalRotation,
		DirectionalFade = (Inherits & Inherit.DirectionalFade) != 0 ? template.DirectionalFade : DirectionalFade,
		FogNearColor = (Inherits & Inherit.FogColor) != 0 ? template.FogNearColor : FogNearColor,
		FogFarColor = (Inherits & Inherit.FogColor) != 0 ? template.FogFarColor : FogFarColor,
		FogNear = (Inherits & Inherit.FogNear) != 0 ? template.FogNear : FogNear,
		FogFar = (Inherits & Inherit.FogFar) != 0 ? template.FogFar : FogFar,
		FogPower = (Inherits & Inherit.FogPower) != 0 ? template.FogPower : FogPower,
		FogMax = (Inherits & Inherit.FogMax) != 0 ? template.FogMax : FogMax,
	};
}

/// <summary>
/// A light form.
/// </summary>
/// <param name="EditorId">The name it's known by in the editor.</param>
/// <param name="Radius">How far it reaches.</param>
/// <param name="Color">Its color, as it's stored in gamma space.</param>
/// <param name="Fade">What its color is multiplied by.</param>
/// <param name="FieldOfView">The full angle of a spot light's cone, in degrees.</param>
/// <param name="Frequency">How many times a second it flickers or pulses.</param>
/// <param name="Amplitude">How far its fade drops when it flickers or pulses.</param>
public sealed record LightForm( string EditorId, float Radius, Color32 Color, LightForm.LightFlags Flags, float Fade, float FieldOfView, float Frequency, float Amplitude )
{
	[Flags]
	public enum LightFlags : uint
	{
		Flicker = 1u << 3,
		FlickerSlow = 1u << 6,
		Pulse = 1u << 7,
		PulseSlow = 1u << 8,
		ShadowSpot = 1u << 10,
		ShadowHemisphere = 1u << 11,
		ShadowOmnidirectional = 1u << 12,
	}

	public bool IsSpot => (Flags & LightFlags.ShadowSpot) != 0;
	public bool HasShadows => (Flags & (LightFlags.ShadowSpot | LightFlags.ShadowHemisphere | LightFlags.ShadowOmnidirectional)) != 0;
	public bool Flickers => (Flags & (LightFlags.Flicker | LightFlags.FlickerSlow)) != 0;
	public bool Pulses => (Flags & (LightFlags.Pulse | LightFlags.PulseSlow)) != 0;

	public static LightForm Read( IReadOnlyList<PluginField> fields )
	{
		string editorId = "";
		float fade = 1;
		PluginField data = default;
		foreach ( var field in fields )
		{
			if ( field.Type == "EDID" ) editorId = field.String();
			if ( field.Type == "FNAM" ) fade = field.Single();
			if ( field.Type == "DATA" ) data = field;
		}
		if ( data.Type is null )
			return null;

		return new LightForm( editorId, data.UInt32( 4 ), data.Color( 8 ), (LightFlags)data.UInt32( 12 ), fade, data.Single( 20 ), data.Single( 28 ), data.Single( 32 ) );
	}
}

/// <summary>
/// What a reference adds to the light it places.
/// </summary>
public readonly record struct LightAdjustment( float Radius, float Fade, float FieldOfView );

/// <summary>
/// An image space form, which is how a cell is turned into what's seen.
/// </summary>
/// <param name="EyeAdaptStrength">How strongly exposure makes up for a dark or bright view.</param>
/// <param name="Saturation">What the saturation is multiplied by.</param>
/// <param name="Brightness">What the brightness is multiplied by.</param>
/// <param name="SunlightScale">What sunlight is multiplied by.</param>
/// <param name="SkyScale">What the sky is multiplied by.</param>
public sealed record ImageSpace( float EyeAdaptStrength, float Saturation, float Brightness, float SunlightScale, float SkyScale )
{
	public static ImageSpace Read( IReadOnlyList<PluginField> fields )
	{
		var hdr = fields.FirstOrDefault( x => x.Type == "HNAM" );
		var cinematic = fields.FirstOrDefault( x => x.Type == "CNAM" );
		return hdr.Type is null || cinematic.Type is null ? null : new ImageSpace( hdr.Single( 32 ), cinematic.Single(), cinematic.Single( 4 ), hdr.Single( 24 ), hdr.Single( 28 ) );
	}
}

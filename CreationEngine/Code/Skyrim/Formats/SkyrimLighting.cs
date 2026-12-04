namespace CreationEngine.Formats;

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

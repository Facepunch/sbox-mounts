using System;
using System.IO;

namespace UnrealEngine2.Formats;

internal sealed class UnrealZone
{
	public Color Ambient { get; }
	public bool DistanceFog { get; }
	public Color FogColor { get; } = Color.Black;
	public Vector2 FogRange { get; }

	public UnrealZone( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		byte brightness = 0, hue = 0, saturation = 255;
		float start = 3000, end = 8000;
		using var reader = new ExportReader( stream, package, export );
		reader.ReadActorHeader( export );
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "AmbientBrightness": brightness = reader.ReadByte(); break;
				case "AmbientHue": hue = reader.ReadByte(); break;
				case "AmbientSaturation": saturation = reader.ReadByte(); break;
				case "bDistanceFog": DistanceFog = tag.BoolValue; break;
				case "DistanceFogStart": start = reader.ReadSingle(); break;
				case "DistanceFogEnd": end = reader.ReadSingle(); break;
				case "DistanceFogColor":
					FogColor = Color32.FromRgb( reader.ReadUInt32() ).ToColor( srgb: true );
					break;
			}
			stream.Position = tag.End;
		}
		Ambient = LightColor( hue, saturation, brightness );
		FogRange = new( start, end );
	}

	// Unreal interpolates between three primaries, with 255 saturation giving white.
	static Color LightColor( byte hue, byte saturation, byte brightness )
	{
		var rgb = hue switch
		{
			< 86 => new Vector3( 85 - hue, hue, 0 ) / 85f,
			< 171 => new Vector3( 0, 170 - hue, hue - 85 ) / 85f,
			_ => new Vector3( (hue - 170) / 85f, 0, (255 - hue) / 84f )
		};
		float value = brightness * (1.4f / 255f);
		float intensity = Math.Min( 1, 0.7f * value / (0.01f + MathF.Sqrt( value )) );
		rgb = Vector3.Lerp( rgb, Vector3.One, saturation / 255f ) * intensity;
		return new Color( rgb.x, rgb.y, rgb.z );
	}
}

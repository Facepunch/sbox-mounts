using System.IO;

namespace UnrealEngine2.Formats;

internal struct UnrealTextureOscillator
{
	public int Material;
	public Vector2 Rate, Phase, Amplitude, PivotTexels, Mode;

	public static UnrealTextureOscillator Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		var uv = new UnrealTextureOscillator { Rate = Vector2.One, Amplitude = Vector2.One * 0.1f };
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Material": uv.Material = reader.ReadIndex(); break;
				case "UOscillationRate": uv.Rate.x = reader.ReadSingle(); break;
				case "VOscillationRate": uv.Rate.y = reader.ReadSingle(); break;
				case "UOscillationAmplitude": uv.Amplitude.x = reader.ReadSingle(); break;
				case "VOscillationAmplitude": uv.Amplitude.y = reader.ReadSingle(); break;
				case "UOscillationPhase": uv.Phase.x = reader.ReadSingle(); break;
				case "VOscillationPhase": uv.Phase.y = reader.ReadSingle(); break;
				case "UOscillationType": uv.Mode.x = reader.ReadByte(); break;
				case "VOscillationType": uv.Mode.y = reader.ReadByte(); break;
				case "UOffset": uv.PivotTexels.x = reader.ReadSingle(); break;
				case "VOffset": uv.PivotTexels.y = reader.ReadSingle(); break;
			}
			stream.Position = tag.End;
		}
		return uv;
	}
}

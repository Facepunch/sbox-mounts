using System.IO;

namespace UnrealEngine2.Formats;

internal enum FrameBufferBlending : byte { Overwrite, Modulate, AlphaBlend, AlphaModulate, Translucent, Darken, Brighten, Invisible }

internal struct UnrealFinalBlend
{
	public int Material, Fallback;
	public FrameBufferBlending Blending;
	public bool ZWrite, ZTest, AlphaTest, TwoSided;
	public byte AlphaRef;

	public static UnrealFinalBlend Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		var blend = new UnrealFinalBlend { ZWrite = true, ZTest = true };
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Material": blend.Material = reader.ReadIndex(); break;
				case "FallbackMaterial": blend.Fallback = reader.ReadIndex(); break;
				case "FrameBufferBlending": blend.Blending = (FrameBufferBlending)reader.ReadByte(); break;
				case "ZWrite": blend.ZWrite = tag.BoolValue; break;
				case "ZTest": blend.ZTest = tag.BoolValue; break;
				case "AlphaTest": blend.AlphaTest = tag.BoolValue; break;
				case "TwoSided": blend.TwoSided = tag.BoolValue; break;
				case "AlphaRef": blend.AlphaRef = reader.ReadByte(); break;
			}
			stream.Position = tag.End;
		}
		return blend;
	}
}

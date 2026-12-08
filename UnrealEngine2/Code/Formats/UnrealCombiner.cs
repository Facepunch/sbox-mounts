using System.IO;

namespace UnrealEngine2.Formats;

internal enum CombineColor : byte { First, Second, Multiply, Add, Subtract, BlendMask, AddMask, Mask }
internal enum CombineAlpha : byte { Mask, Multiply, Add, First, Second }

internal struct UnrealCombiner
{
	public int First, Second, Mask, Fallback;
	public CombineColor ColorOperation;
	public CombineAlpha AlphaOperation;
	public bool InvertMask, Modulate2X, Modulate4X;

	public static UnrealCombiner Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		var value = new UnrealCombiner();
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Material1": value.First = reader.ReadIndex(); break;
				case "Material2": value.Second = reader.ReadIndex(); break;
				case "Mask": value.Mask = reader.ReadIndex(); break;
				case "FallbackMaterial": value.Fallback = reader.ReadIndex(); break;
				case "CombineOperation": value.ColorOperation = (CombineColor)reader.ReadByte(); break;
				case "AlphaOperation": value.AlphaOperation = (CombineAlpha)reader.ReadByte(); break;
				case "InvertMask": value.InvertMask = tag.BoolValue; break;
				case "Modulate2X": value.Modulate2X = tag.BoolValue; break;
				case "Modulate4X": value.Modulate4X = tag.BoolValue; break;
			}
			stream.Position = tag.End;
		}
		return value;
	}
}

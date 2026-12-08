using System.IO;

namespace UnrealEngine2.Formats;

internal enum OutputBlending : byte { Normal, Masked, Modulate, Translucent, Invisible, Brighten, Darken }

internal struct UnrealShader
{
	public int Diffuse, Opacity, Specular, SpecularityMask, SelfIllumination, SelfIlluminationMask, Detail, Fallback;
	public float DetailScale;
	public OutputBlending Blending;
	public bool TwoSided, Wireframe, ModulateStaticLighting2X, PerformLightingOnSpecularPass;

	public readonly FrameBufferBlending FrameBufferBlend => Blending switch
	{
		OutputBlending.Normal when Opacity != 0 => FrameBufferBlending.AlphaBlend,
		OutputBlending.Normal or OutputBlending.Masked => FrameBufferBlending.Overwrite,
		OutputBlending.Modulate => FrameBufferBlending.Modulate,
		OutputBlending.Translucent => FrameBufferBlending.Translucent,
		OutputBlending.Invisible => FrameBufferBlending.Invisible,
		OutputBlending.Brighten => FrameBufferBlending.Brighten,
		OutputBlending.Darken => FrameBufferBlending.Darken,
		_ => throw new InvalidDataException( "Invalid shader output blend." )
	};

	public static UnrealShader Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		var shader = new UnrealShader();
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Diffuse": shader.Diffuse = reader.ReadIndex(); break;
				case "Opacity": shader.Opacity = reader.ReadIndex(); break;
				case "Specular": shader.Specular = reader.ReadIndex(); break;
				case "SpecularityMask": shader.SpecularityMask = reader.ReadIndex(); break;
				case "SelfIllumination": shader.SelfIllumination = reader.ReadIndex(); break;
				case "SelfIlluminationMask": shader.SelfIlluminationMask = reader.ReadIndex(); break;
				case "Detail": shader.Detail = reader.ReadIndex(); break;
				case "DetailScale": shader.DetailScale = reader.ReadSingle(); break;
				case "FallbackMaterial": shader.Fallback = reader.ReadIndex(); break;
				case "OutputBlending": shader.Blending = (OutputBlending)reader.ReadByte(); break;
				case "TwoSided": shader.TwoSided = tag.BoolValue; break;
				case "Wireframe": shader.Wireframe = tag.BoolValue; break;
				case "ModulateStaticLighting2X": shader.ModulateStaticLighting2X = tag.BoolValue; break;
				case "PerformLightingOnSpecularPass": shader.PerformLightingOnSpecularPass = tag.BoolValue; break;
			}
			stream.Position = tag.End;
		}
		return shader;
	}
}

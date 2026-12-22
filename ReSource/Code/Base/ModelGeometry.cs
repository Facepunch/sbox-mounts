using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Respawn;

internal static class SourceModelBuilder
{
	[StructLayout( LayoutKind.Sequential )]
	public struct SkinnedVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord, Color32 blendIndices, Color32 blendWeights )
	{
		[VertexLayout.Position]
		public Vector3 position = position;

		[VertexLayout.Normal]
		public Vector3 normal = normal;

		[VertexLayout.Tangent]
		public Vector4 tangent = tangent;

		[VertexLayout.TexCoord]
		public Vector2 texcoord = texcoord;

		[VertexLayout.BlendIndices]
		public Color32 blendIndices = blendIndices;

		[VertexLayout.BlendWeight]
		public Color32 blendWeights = blendWeights;
	}
}

internal static class MdlFile
{
	internal delegate BakedClip BakeSequenceStack( string[] layers, Dictionary<string, float> parameters, int frames );

	internal readonly record struct BakedClip( Transform[][] Frames, Dictionary<string, float[]> Releases = null, Dictionary<string, float[][]> Ground = null );

	internal sealed record ImportedAnimation( string Name, float FrameRate, bool Looping, int FrameCount, Func<BakedClip> ReadFrames,
		SourceModelSequenceData Metadata, SourceModelPoseLayerData PoseLayer = null, bool Delta = false );

	internal sealed record ImportedAnimations( IReadOnlyList<ImportedAnimation> Clips, SourceModelPoseParameterData[] PoseParameters,
		IReadOnlyList<(string Name, float[] Weights)> BoneMasks, IReadOnlyList<(string Name, int Parent)> IkBones, string[] IkEndBones,
		string[] GroundBones, BakeSequenceStack BakeStack = null )
	{
		public SourceModelSequenceData[] StoredSequences()
		{
			var sequences = Clips.Where( clip => clip.Metadata is not null ).Select( clip => clip.Metadata ).ToArray();
			foreach ( var sequence in sequences )
			{
				if ( sequence.Activity is { Length: 0 } ) sequence.Activity = null;
				if ( sequence.Events is { Length: 0 } ) sequence.Events = null;
				if ( sequence.BlendAxes is { Length: 0 } ) sequence.BlendAxes = null;
				if ( sequence.BlendGrid is { Length: 0 } ) sequence.BlendGrid = null;
				if ( sequence.BlendGridMovement is { Length: 0 } ) sequence.BlendGridMovement = null;
				if ( sequence.BlendGridSpeeds is { Length: 0 } ) sequence.BlendGridSpeeds = null;
				if ( sequence.BlendPositions is { Length: 0 } ) sequence.BlendPositions = null;
				if ( sequence.BlendClips is { Length: 0 } ) sequence.BlendClips = null;
				if ( sequence.AdditiveLayers is { Length: 0 } ) sequence.AdditiveLayers = null;
				if ( sequence.ActivityModifiers is { Length: 0 } ) sequence.ActivityModifiers = null;
				if ( sequence.IkTargets is { Length: 0 } ) sequence.IkTargets = null;
			}
			return sequences;
		}
	}

	internal static Rotation AngleQuaternion( float x, float y, float z )
	{
		var (sr, cr) = MathF.SinCos( x * 0.5f );
		var (sp, cp) = MathF.SinCos( y * 0.5f );
		var (sy, cy) = MathF.SinCos( z * 0.5f );
		return new Rotation(
			sr * cp * cy - cr * sp * sy,
			cr * sp * cy + sr * cp * sy,
			cr * cp * sy - sr * sp * cy,
			cr * cp * cy + sr * sp * sy );
	}

	internal static bool IsDataError( Exception e ) => e is IOException or InvalidDataException or EndOfStreamException or NotSupportedException
		or ArgumentException or IndexOutOfRangeException or ArithmeticException;
}

internal static class ModelLoader
{
	internal const string MirroredView = "mirrored.vmdl";

	internal static Task<Model> LoadAsync( string path ) => Model.LoadAsync( path );
}

internal static class SourceWaterMap
{
	internal static bool IsUnderwater( Scene scene, Vector3 point ) => false;
	internal static float? ExplosionDepth( Scene scene, Vector3 point ) => null;
}

internal static class WaterImpact
{
	internal static bool TrySplash( Scene scene, Vector3 start, Vector3 end ) => false;
	internal static void ProjectileCrossing( Scene scene, Vector3 start, Vector3 end ) { }
}

internal static class PropFire
{
	internal static void Ignite( Prop prop, float lifetime = 10f ) { }
}

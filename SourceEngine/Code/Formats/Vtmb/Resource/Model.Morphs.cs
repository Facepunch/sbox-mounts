using System;
using System.IO;

namespace Source1.Vtmb;

internal sealed partial class SourceModelBuilder
{
	/// <summary>
	/// One morph per flex descriptor, shaped as the game draws the descriptor at full weight: each
	/// flex contributes by its target window evaluated at 1. A multistage descriptor, whose flexes
	/// cover different parts of its weight range, also gets one <c>{name}_stage{n}</c> morph per
	/// window, so the shapes the full-weight morph leaves out stay available.
	/// </summary>
	private static BBox[] AddMeshMorphs( MdlFile mdl, MdlFile.StudioMesh mesh, ReadOnlySpan<int> originalToOutput,
		string[] flexNames, Mesh renderMesh, int vertexCount )
	{
		var morphs = new Dictionary<string, List<MorphDelta>>( StringComparer.OrdinalIgnoreCase );
		for ( int flexIndex = 0; flexIndex < mesh.NumFlexes; flexIndex++ )
		{
			var flex = mdl.GetMeshFlex( mesh, flexIndex );
			if ( flex.FlexDesc < 0 || flex.FlexDesc >= flexNames.Length )
				continue;

			var name = flexNames[flex.FlexDesc];
			if ( string.IsNullOrWhiteSpace( name ) )
				continue;

			var window = MdlFile.GetFlexWindow( flex );
			var fullWeight = MdlFile.GetFlexWeight( window, 1 );
			var stages = mdl.GetFlexStages( flex.FlexDesc );
			var stageName = stages.Count > 1 ? $"{name}_stage{IndexOf( stages, window )}" : null;

			foreach ( var anim in mdl.GetFlexVertAnims( flex ) )
			{
				var remappedIndex = originalToOutput[anim.Index];
				if ( remappedIndex < 0 )
					continue;
				if ( fullWeight > 0 )
					Add( name, new MorphDelta( remappedIndex, anim.PositionDelta * fullWeight, anim.NormalDelta * fullWeight ) );
				if ( stageName is not null )
					Add( stageName, new MorphDelta( remappedIndex, anim.PositionDelta, anim.NormalDelta ) );
			}
		}

		var bounds = morphs.Count > 0 ? new BBox[vertexCount] : null;
		foreach ( var (name, deltas) in morphs )
		{
			var merged = MergeDeltas( deltas );
			foreach ( var delta in merged )
			{
				if ( !IsFinite( delta.PositionDelta ) || !IsFinite( delta.NormalDelta ) )
					throw new InvalidDataException( "Model morph contains a non-finite delta." );
				ref var vertexBounds = ref bounds[delta.VertexIndex];
				vertexBounds.Mins += Vector3.Min( Vector3.Zero, delta.PositionDelta );
				vertexBounds.Maxs += Vector3.Max( Vector3.Zero, delta.PositionDelta );
			}
			renderMesh.AddMorph( name, merged );
		}
		return bounds;

		void Add( string name, MorphDelta delta )
		{
			if ( !morphs.TryGetValue( name, out var deltas ) )
				morphs[name] = deltas = [];
			deltas.Add( delta );
		}
	}

	private static int IndexOf( IReadOnlyList<Vector4> stages, Vector4 window )
	{
		for ( var i = 0; i < stages.Count; i++ )
			if ( stages[i].Equals( window ) )
				return i;
		throw new InvalidOperationException( "Flex window is not one of its descriptor's stages." );
	}

	private static MorphDelta[] MergeDeltas( List<MorphDelta> deltas )
	{
		var byVertex = new Dictionary<int, (Vector3 Position, Vector3 Normal)>();
		foreach ( var delta in deltas )
		{
			byVertex.TryGetValue( delta.VertexIndex, out var sum );
			byVertex[delta.VertexIndex] = (sum.Position + delta.PositionDelta, sum.Normal + delta.NormalDelta);
		}
		return byVertex.Select( pair => new MorphDelta( pair.Key, pair.Value.Position, pair.Value.Normal ) ).ToArray();
	}
}

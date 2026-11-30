using System;

namespace Source1;

internal sealed partial class SourceModelBuilder
{
	private const int STUDIOHDR_FLAGS_VERT_ANIM_FIXED_POINT_SCALE = 0x00200000;

	private static BBox[] AddMeshMorphs( MdlFile mdl, MdlFile.StudioMesh mesh, ReadOnlySpan<int> originalToOutput,
		string[] flexNames, Mesh renderMesh, int vertexCount, VertexTransform[] vertexTransforms )
	{
		bool useFixedPoint = (mdl.Flags & STUDIOHDR_FLAGS_VERT_ANIM_FIXED_POINT_SCALE) != 0;
		var fixedPointScale = mdl.VertAnimFixedPointScale;
		Vector3 Decode( short x, short y, short z ) => useFixedPoint
			? new Vector3( x * fixedPointScale, y * fixedPointScale, z * fixedPointScale )
			: new Vector3( HalfToFloat( x ), HalfToFloat( y ), HalfToFloat( z ) );

		var morphs = new Dictionary<string, List<MorphDelta>>( StringComparer.OrdinalIgnoreCase );
		void Add( string name, int index, Vector3 position, Vector3 normal, float weight )
		{
			if ( weight <= 0 ) return;
			if ( !morphs.TryGetValue( name, out var list ) ) morphs[name] = list = [];
			list.Add( new MorphDelta( index, position * weight, normal * weight ) );
		}
		for ( int flexIndex = 0; flexIndex < mesh.NumFlexes; flexIndex++ )
		{
			var flex = mdl.GetMeshFlex( mesh, flexIndex );

			if ( flex.FlexDesc < 0 || flex.FlexDesc >= flexNames.Length )
				continue;

			string ShapeName( int descriptor ) => mdl.FlexRules is null ? flexNames[descriptor] : mdl.ShapeName( descriptor, flex );
			var name = ShapeName( flex.FlexDesc );
			if ( string.IsNullOrWhiteSpace( name ) )
				continue;
			var pairName = flex.FlexPair == 0 ? null : ShapeName( flex.FlexPair );
			if ( pairName is not null && string.IsNullOrWhiteSpace( pairName ) )
				throw new InvalidDataException( "MDL paired flex has an empty descriptor name." );
			if ( string.Equals( name, pairName, StringComparison.OrdinalIgnoreCase ) )
				pairName = null;

			var vertAnims = mdl.GetFlexVertAnims( flex );
			var delayed = ModelFlexRules.DelayedName( name );
			var delayedPair = pairName is null ? null : ModelFlexRules.DelayedName( pairName );
			foreach ( var anim in vertAnims )
			{
				var remappedIndex = originalToOutput[anim.Index];
				if ( remappedIndex < 0 )
					continue;

				var posDelta = Decode( anim.DeltaX, anim.DeltaY, anim.DeltaZ );
				var normalDelta = Decode( anim.NormalDeltaX, anim.NormalDeltaY, anim.NormalDeltaZ );
				var pairWeight = pairName is null ? 0 : anim.Side * (1.0f / 255.0f);
				var speed = mdl.FlexRules is null ? 1 : anim.Speed / 255f;
				// Studio blends immediate and delayed displacement independently at each vertex.
				Add( name, remappedIndex, posDelta, normalDelta, (1 - pairWeight) * speed );
				Add( delayed, remappedIndex, posDelta, normalDelta, (1 - pairWeight) * (1 - speed) );
				if ( pairName is null ) continue;
				Add( pairName, remappedIndex, posDelta, normalDelta, pairWeight * speed );
				Add( delayedPair, remappedIndex, posDelta, normalDelta, pairWeight * (1 - speed) );
			}
		}

		var bounds = morphs.Count > 0 ? new BBox[vertexCount] : null;
		foreach ( var (name, vertices) in morphs )
		{
			var deltas = vertices.ToArray();
			foreach ( ref var delta in deltas.AsSpan() )
			{
				if ( !IsFinite( delta.PositionDelta ) || !IsFinite( delta.NormalDelta ) )
					throw new InvalidDataException( "Model morph contains a non-finite delta." );
				ref var vertexBounds = ref bounds[delta.VertexIndex];
				vertexBounds.Mins += Vector3.Min( Vector3.Zero, delta.PositionDelta );
				vertexBounds.Maxs += Vector3.Max( Vector3.Zero, delta.PositionDelta );
				if ( vertexTransforms is not null )
				{
					var transform = vertexTransforms[delta.VertexIndex];
					delta = new MorphDelta( delta.VertexIndex, transform.Direction( delta.PositionDelta ), transform.Direction( delta.NormalDelta ) );
				}
			}
			renderMesh.AddMorph( name, deltas.AsSpan() );
		}
		return bounds;
	}

	private static float HalfToFloat( short value )
	{
		return (float)BitConverter.Int16BitsToHalf( value );
	}
}

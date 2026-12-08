namespace GoldSrc.Bsp;

/// <summary>Compressed BSP visibility shared by level transitions and dormant actors.</summary>
internal sealed class MapVisibility( Node[] nodes, Plane[] planes, int[] offsets, byte[] data, int rowSize )
{
	internal static MapVisibility From( BspFile bsp ) => bsp.Visibility.Length == 0 || bsp.Nodes.Length == 0 ? null :
		new( bsp.Nodes, bsp.Planes, bsp.Leaves.Select( leaf => leaf.VisOffset ).ToArray(), bsp.Visibility, (bsp.Models[0].VisLeafCount + 7) / 8 );

	internal VisibilityRow At( Vector3 origin )
	{
		var offset = offsets[BspFile.LeafAt( nodes, planes, origin )];
		if ( offset < 0 ) return null;

		// A zero byte is followed by the number of empty bytes in the run.
		var row = new byte[rowSize];
		for ( int i = 0; i < row.Length && offset < data.Length; )
		{
			var value = data[offset++];
			if ( value != 0 ) row[i++] = value;
			else if ( offset < data.Length ) i += data[offset++];
		}
		return new( nodes, planes, row );
	}

}

internal sealed class VisibilityRow( Node[] nodes, Plane[] planes, byte[] visible )
{
	internal bool Contains( Vector3 point ) => VisibleLeaf( BspFile.LeafAt( nodes, planes, point ) );

	private bool VisibleLeaf( int leaf )
	{
		// Leaf zero is solid and has no bit in the PVS.
		int bit = leaf - 1;
		return bit >= 0 && bit / 8 < visible.Length && (visible[bit / 8] & (1 << (bit % 8))) != 0;
	}

	internal bool Contains( BBox bounds ) => Intersects( 0, bounds.Center, bounds.Size * 0.5f );

	private bool Intersects( int index, Vector3 center, Vector3 halfSize )
	{
		if ( index < 0 ) return VisibleLeaf( ~index );
		var node = nodes[index];
		var plane = planes[node.PlaneNum];
		float distance = Vector3.Dot( plane.Normal, center ) - plane.Distance;
		float extent = Vector3.Dot( plane.Normal.Abs(), halfSize );
		return (distance + extent >= 0 && Intersects( node.Child0, center, halfSize ))
			|| (distance - extent <= 0 && Intersects( node.Child1, center, halfSize ));
	}
}

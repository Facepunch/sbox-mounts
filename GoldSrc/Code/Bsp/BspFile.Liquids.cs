using System.IO;

namespace GoldSrc.Bsp;

internal partial class BspFile
{
	/// <summary>Returns the plane boundaries of the liquid leaves in a BSP model.</summary>
	internal IEnumerable<Vector4[]> LiquidCells( BspModel model, Vector3 origin )
	{
		var planes = new List<Vector4>();
		var cells = new List<Vector4[]>();
		Collect( (int)model.HeadNode0 );
		return cells;

		void Collect( int index )
		{
			if ( index < 0 )
			{
				var contents = Leaves[-1 - index].Contents;
				if ( contents is (>= -5 and <= -3) or (>= -14 and <= -9) )
					cells.Add( planes.ToArray() );
				return;
			}

			if ( planes.Count >= 256 ) throw new InvalidDataException( "Invalid GoldSrc BSP node tree." );
			var node = Nodes[index];
			var plane = Planes[node.PlaneNum];
			var distance = plane.Distance + Vector3.Dot( plane.Normal, origin );
			var front = new Vector4( plane.Normal.x, plane.Normal.y, plane.Normal.z, distance );
			planes.Add( front );
			Collect( node.Child0 );
			planes[^1] = -front;
			Collect( node.Child1 );
			planes.RemoveAt( planes.Count - 1 );
		}
	}
}

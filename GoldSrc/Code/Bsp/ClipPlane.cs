namespace GoldSrc.Bsp;

public readonly record struct ClipPlane( Vector3 Normal, float Distance, int Front, int Back )
{
	internal static bool IsSolid( ClipPlane[] planes, Vector3 point )
	{
		int index = 0;
		for ( int i = 0; i < planes.Length && (uint)index < planes.Length; ++i )
		{
			var node = planes[index];
			index = Vector3.Dot( node.Normal, point ) >= node.Distance ? node.Front : node.Back;
		}
		return index == Leaf.ContentsSolid;
	}
}

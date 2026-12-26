namespace Source1.Vtmb;

partial class MapLoader
{
	/// <summary>The world's region map, when the map has more than one sealed region (see <c>Bsp.Regions.cs</c>).</summary>
	private SourceRegionMap _regionMap;

	private void BuildRegionMap( BspFile bsp, GameObject world )
	{
		_regionMap = null;
		if ( bsp.Regions.Length == 0 )
			return;
		var (nodes, root) = bsp.BuildRegionTree();
		_regionMap = world.AddComponent<SourceRegionMap>();
		_regionMap.Nodes = nodes.Select( node => new SourceRegionMap.Node { Plane = node.Plane, Front = node.Front, Back = node.Back } ).ToList();
		_regionMap.Root = root;
		_regionMap.Regions = [.. bsp.Regions];
		_regionMap.SkyRegions = [.. bsp.SkyRegions];
	}

	/// <summary>Marks an object as part of a region, so cameras in other regions do not draw it. The skybox pass has no regions.</summary>
	private void TagRegion( GameObject target, int region )
	{
		if ( !skybox && region >= 0 )
			target.Tags.Add( SourceRegionMap.Tag( region ) );
	}

	/// <summary>Marks an object that can move between regions; <see cref="SourceRegionMap"/> keeps its region tag current.</summary>
	private void TagMobile( GameObject target )
	{
		if ( !skybox && _regionMap is not null )
			target.Tags.Add( SourceRegionMap.MobileTag );
	}
}

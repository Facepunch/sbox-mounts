using System;

namespace Source1.Vtmb;

internal partial class BspFile
{
	internal struct WaterData
	{
		public float SurfaceHeight;
		public float MinimumHeight;
		public short TexInfo;
		private short padding;
	}

	internal WaterData[] Water = [];
	internal short[] leafWaterIds = [];

	void ReadWater( Stream stream, long start, (int offset, int length, int version) lump )
	{
		Water = ReadLump<WaterData>( stream, start, lump );
		if ( Water.Length == 0 ) return;
		leafWaterIds = new short[Leaves.Length];
		for ( var i = 0; i < leafWaterIds.Length; i++ )
			leafWaterIds[i] = BitConverter.ToInt16( _leafData, i * 32 + 28 );
		foreach ( var data in Water )
		{
			if ( !float.IsFinite( data.SurfaceHeight ) || !float.IsFinite( data.MinimumHeight ) || data.MinimumHeight > data.SurfaceHeight )
				throw new InvalidDataException( "Invalid BSP water heights." );
			if ( data.TexInfo != -1 )
				ValidateRange( data.TexInfo, 1, TexInfos.Length, "Water texture info" );
		}
		foreach ( var id in leafWaterIds )
			if ( id != -1 ) ValidateRange( id, 1, Water.Length, "Leaf water index" );
	}

	internal (List<SourceWaterMap.Node> Nodes, int Root) BuildWaterTree()
	{
		if ( Water.Length == 0 ) return ([], -1);
		var (nodes, root) = ReduceLeafTree( leafIndex =>
		{
			var leaf = Leaves[leafIndex];
			return leaf.Area != SkyboxArea && (leaf.Contents & (BspContents.Water | BspContents.Slime)) != 0 ? leafWaterIds[leafIndex] : -1;
		} );
		return (nodes.Select( node => new SourceWaterMap.Node { Plane = node.Plane, Front = node.Front, Back = node.Back } ).ToList(), root);
	}
}

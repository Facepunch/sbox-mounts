using System;
using System.Runtime.InteropServices;
using BspFile = GoldSrc.Bsp.BspFile;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private GameObject AddWaterVolume( BspFile bsp, int modelIndex, GameObject parent, Vector3 origin )
	{
		var model = bsp.Models[modelIndex];
		var bounds = new BBox( model.Mins, model.Maxs );
		var volume = new GameObject( parent, false, "water" ) { LocalPosition = bounds.Center - origin };
		volume.Tags.Add( "water" );
		volume.Tags.Add( LiquidBrush.WaterTag );
		var name = $"{BrushModelName( modelIndex )}_water.vphys";
		var physics = GetVolumePhysics( bsp, modelIndex, name );
		AddCollider( volume, physics, modelIndex == 0, trigger: true );
		volume.Enabled = true;
		return volume;
	}

	private PhysicsGroupDescription GetTriggerPhysics( BspFile bsp, int modelIndex ) =>
		GetVolumePhysics( bsp, modelIndex, $"{BrushModelName( modelIndex )}_trigger.vphys" );

	private PhysicsGroupDescription GetVolumePhysics( BspFile bsp, int modelIndex, string name )
	{
		if ( _physicsResources.TryGetValue( name, out var physics ) ) return physics;
		var model = bsp.Models[modelIndex];
		var bounds = new BBox( model.Mins, model.Maxs );
		var body = new PhysicsBodyBuilder();
		var slopes = new List<Plane>();
		var shapes = 0;
		void Visit( int index, BBox cell )
		{
			if ( index >= 0 )
			{
				var node = bsp.Nodes[index];
				var plane = bsp.Planes[node.PlaneNum];
				Clip( node.Child0, cell, -plane.Normal, -plane.Distance );
				Clip( node.Child1, cell, plane.Normal, plane.Distance );
				return;
			}

			var contents = bsp.Leaves[~index].Contents;
			if ( modelIndex == 0 ? !LiquidBrush.IsLiquid( contents ) : contents == -1 ) return;
			var transform = new Transform( cell.Center - bounds.Center );
			var planes = slopes.Where( p => p.GetDistance( cell.Center ) > -Vector3.Dot( p.Normal.Abs(), cell.Size ) * 0.5f ).ToList();
			if ( planes.Count == 0 ) body.AddBox( cell.Size * 0.5f, transform );
			else
			{
				for ( int axis = 0; axis < 3; axis++ )
				{
					var normal = Vector3.Zero;
					normal[axis] = 1;
					planes.Add( new Plane( normal, cell.Maxs[axis] ) );
					planes.Add( new Plane( -normal, -cell.Mins[axis] ) );
				}
				var points = new List<Vector3>();
				for ( int i = 0; i < planes.Count; i++ )
				for ( int j = 0; j < i; j++ )
				for ( int k = 0; k < j; k++ )
				{
					if ( Plane.GetIntersection( planes[i], planes[j], planes[k] ) is not { } point ) continue;
					if ( planes.All( p => p.GetDistance( point ) <= 0.01f ) && !points.Contains( point - cell.Center ) )
						points.Add( point - cell.Center );
				}
				if ( points.Count < 4 ) return;
				body.AddHull( CollectionsMarshal.AsSpan( points ), transform );
			}
			shapes++;
		}

		void Clip( int index, BBox cell, Vector3 normal, float distance )
		{
			if ( index < 0 && bsp.Leaves[~index].Contents == -1 ) return;
			for ( int axis = 0; axis < 3; axis++ )
			{
				if ( MathF.Abs( normal[axis] ) != 1 || normal[(axis + 1) % 3] != 0 || normal[(axis + 2) % 3] != 0 ) continue;
				if ( normal[axis] > 0 ) cell.Maxs[axis] = MathF.Min( cell.Maxs[axis], distance );
				else cell.Mins[axis] = MathF.Max( cell.Mins[axis], -distance );
				if ( cell.Mins[axis] < cell.Maxs[axis] ) Visit( index, cell );
				return;
			}
			slopes.Add( new Plane( normal, distance ) );
			Visit( index, cell );
			slopes.RemoveAt( slopes.Count - 1 );
		}

		Visit( (int)model.HeadNode0, bounds );
		if ( shapes == 0 ) return null;
		return _physicsResources[name] = PhysicsGroupDescription.Create( name, [body] );
	}
}

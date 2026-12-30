using Sandbox;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace BlueCastle;

// Keep the low detail skyline until a complete, collidable replacement
// is available. Do not build forty million triangles on entering the map.
[Hide]
public sealed class CityStreaming : Component, Component.ExecuteInEditor
{
	[Property] public string Layout { get; set; } = "";
	Vector3 start;
	const float Detail = 72 * Placement.Inches;
	const float PropRange = 64 * Placement.Inches;
	const float Margin = 18 * Placement.Inches;
	readonly Dictionary<int, GameObject> skyline = new();
	readonly Dictionary<int, GameObject> nearby = new();
	readonly Dictionary<CityLayout.Group, GameObject> clusters = new();
	readonly Dictionary<string, Model> props = new();
	readonly Queue<Action> queue = new();
	readonly Dictionary<string, Model> objects = new();
	readonly Dictionary<string, (Model Panel, Vector3 Pivot)> secondLeaves = new();
	readonly Dictionary<CityObjects.Instance, int> taken = new();
	readonly Dictionary<CityObjects.Cell, GameObject> active = new();
	Dictionary<CityObjects.Cell, List<CityObjects.Instance>> districts;
	MapTextures shared;

	DeadRising3Mount mount;
	CityLayout city;
	CityTextures images;
	MapTextures local;
	MapMaterialLoader materials;
	Vector3 focus;
	int serial;

	protected override void OnStart()
	{
		mount = DeadRising3Mount.Current;
		if ( mount is null ) return;
		var setting = CitySetting.Layouts.First( x => x.Key == Layout );
		start = setting.Start;
		city = new CityLayout( mount.OpenMapFile );
		images = new CityTextures( mount.OpenMapFile );
		images.Index();
		materials = new MapMaterialLoader( mount.Ident + "_city", key => images.Read( key ) ?? local?.ReadProp( key ), city: true );

		districts = new CityObjects( mount.OpenMapFile, setting.Select( mount.Levels ), mount.Additional ).Districts();
		focus = start;
		foreach ( var zone in city.Zones )
		{
			if ( zone.Proxy.Count > 0 || zone.PartialSkyline ) skyline[zone.Number] = Build( zone, false );
			if ( zone.Horizon || zone.Distance( focus ) < 40 * Placement.Inches ) Load( zone );
		}
		foreach ( var group in city.Props )
			if ( group.Distance( focus ) < 30 * Placement.Inches ) Scatter( group );
		foreach ( var cell in districts.Keys )
			if ( cell.Distance( focus ) < 30 * Placement.Inches ) Populate( cell );
		Schedule( focus );
	}

	protected override void OnUpdate()
	{
		if ( city is null ) return;
		if ( Scene.Camera.IsValid() )
		{
			var point = WorldTransform.PointToLocal( Scene.Camera.WorldPosition ) + start;
			if ( (point - focus).Length > 12 * Placement.Inches ) Schedule( point );
		}

		var timer = Stopwatch.StartNew();
		while ( queue.Count > 0 && timer.ElapsedMilliseconds < 7 ) queue.Dequeue()();
	}

	void Schedule( Vector3 center )
	{
		focus = center;
		queue.Clear();
		var fetch = new List<(float Distance, Action Load)>();
		foreach ( var zone in city.Zones )
		{
			if ( zone.Horizon ) continue;
			float distance = zone.Distance( center );
			if ( nearby.TryGetValue( zone.Number, out var block ) )
			{
				if ( distance < Detail + Margin ) continue;
				nearby.Remove( zone.Number );
				block.Destroy();
				if ( skyline.TryGetValue( zone.Number, out var proxy ) ) proxy.Enabled = true;
			}
			else if ( distance <= Detail ) fetch.Add( (distance, () => Load( zone )) );
		}

		foreach ( var group in city.Props )
		{
			float distance = group.Distance( center );
			if ( clusters.TryGetValue( group, out var objects ) )
			{
				if ( distance < PropRange + Margin ) continue;
				clusters.Remove( group );
				objects.Destroy();
			}
			else if ( distance <= PropRange ) fetch.Add( (distance, () => Scatter( group )) );
		}

		foreach ( var cell in districts.Keys )
		{
			float distance = cell.Distance( center );
			if ( active.TryGetValue( cell, out var district ) )
			{
				if ( distance <= PropRange + Margin ) continue;
				active.Remove( cell );
				district.Destroy();
			}
			else if ( distance < PropRange ) fetch.Add( (distance, () => Populate( cell )) );
		}

		foreach ( var item in fetch.OrderBy( x => x.Distance ) ) queue.Enqueue( item.Load );
	}

	void Load( CityLayout.Zone zone )
	{
		if ( nearby.ContainsKey( zone.Number ) ) return;
		nearby[zone.Number] = Build( zone, true );
		if ( skyline.TryGetValue( zone.Number, out var proxy ) ) proxy.Enabled = false;
	}

	GameObject Container( string name )
	{
		var go = new GameObject( GameObject, false, name );
		go.Flags |= GameObjectFlags.NotSaved;
		go.NetworkMode = NetworkMode.Never;
		return go;
	}

	void Previews( byte[] data )
	{
		using var source = new MemoryStream( data, writable: false );
		foreach ( var (name, record) in BigArchive.Open( data ) )
			if ( name.EndsWith( ".tex" ) && record.Length >= 24 ) local.Add( record.Read( source ) );
	}

	GameObject Build( CityLayout.Zone zone, bool full )
	{
		var parts = full || zone.PartialSkyline ? zone.Full : zone.Proxy;
		var name = (full ? "Zone " : "Skyline ") + zone.Number;
		var root = Container( name );
		var batch = new MapModelLoader();
		var shift = Placement.Identity with { Position = -start };
		using var stream = mount.OpenMapFile( parts[0].File );
		local = new MapTextures();
		foreach ( var group in parts )
		{
			var bytes = group.Record.Read( stream );
			Previews( bytes );
			foreach ( var mesh in MapGeometry.Read( bytes, true ) )
			{
				if ( !full && zone.PartialSkyline ) mesh.Draws.RemoveAll( d => !zone.SkylineShape( d.Shape ) );
				if ( zone.Number is 84 or 5001 or 5002 )
				{
					batch.Add( mesh, shift, (draw, _, point) =>
					{
						if ( mesh.Nodes is not null && mesh.Nodes.TryGetValue( draw.Shape, out var node ) )
							point = node.Transform( point );
						return CityLayout.ClearFreeway( draw.Shape, point ) - start;
					} );
				}
				else batch.Add( mesh, shift );
			}
		}
		var model = batch.Build( $"{mount.Ident}_district_{serial++}", materials, full );
		local = null;
		MapModelLoader.Place( root, name, model, Placement.Identity, full );
		root.Enabled = true;
		return root;
	}

	void Populate( CityObjects.Cell cell )
	{
		var root = Container( $"District {cell.X}, {cell.Y}" );
		active.Add( cell, root );
		foreach ( var item in districts[cell] )
		{
			var source = item.Source;
			if ( !objects.TryGetValue( source.Name, out var model ) )
			{
				var (data, textures) = source.Load( mount.OpenMapFile );
				string key = $"{mount.Ident}_object_{objects.Count}";
				var finishes = new MapMaterialLoader( key, name => textures.ReadProp( name ) ?? SharedImage( name ), city: true );
				var batch = new MapModelLoader();
				foreach ( var mesh in MapGeometry.Read( data, true ) )
				{
					if ( item.Door && mesh.Nodes is not null && mesh.Nodes.TryGetValue( "GEO_door_rightShape", out var node ) )
					{
						// The right leaf and its glass share a bone. Build them around
						// that pivot so the two halves swing in opposite directions.
						var pivot = node.Position;
						bool OnRight( Draw draw ) => mesh.Nodes.TryGetValue( draw.Shape, out var part ) && part.Position == pivot;
						var side = new MapModelLoader();
						side.Add( mesh with { Draws = mesh.Draws.Where( OnRight ).ToList() }, Placement.Identity with { Position = -pivot } );
						secondLeaves[source.Name] = (side.Build( key + "_right", finishes ), pivot);
						batch.Add( mesh with { Draws = mesh.Draws.Where( d => !OnRight( d ) ).ToList() }, Placement.Identity );
					}
					else batch.Add( mesh, Placement.Identity );
				}
				model = batch.Build( key, finishes );
				objects[source.Name] = model;
			}
			var pose = item.Pose with { Position = item.Pose.Position - start };
			var go = MapModelLoader.Place( root, source.Name, model, pose );
			if ( go is null ) continue;
			if ( !item.Door )
			{
				// A district may stream out and return during the same session.
				var shelf = DisplayStock.Attach( go, mount );
				if ( shelf is not null )
				{
					shelf.Taken = taken.GetValueOrDefault( item );
					shelf.Consumed = count => taken[item] = count;
				}
				continue;
			}
			var left = ShopDoor.Attach( go, model );
			if ( secondLeaves.TryGetValue( source.Name, out var other ) && other.Panel is not null )
			{
				var rightPose = pose with { Position = pose.Transform( other.Pivot ) };
				var right = ShopDoor.Attach( MapModelLoader.Place( root, source.Name, other.Panel, rightPose ), other.Panel );
				left.Partner = right;
				right.Partner = left;
			}
		}
		root.Enabled = true;
	}

	MapTextures.Image? SharedImage( string name )
	{
		// Some combination items use tape from another item package.
		if ( name != "tape_black_cm" ) return null;
		if ( shared is null )
		{
			shared = new MapTextures();
			using var stream = mount.OpenMapFile( "data/dynamicprops_dr3/dlc/dlc_chainsaw_gun.hrt" );
			if ( stream is not null && stream.Length is >= 24 and <= 16777216 )
			{
				var bytes = new byte[(int)stream.Length];
				stream.ReadExactly( bytes );
				shared.Add( bytes );
			}
		}
		return shared.Read( name );
	}

	void Scatter( CityLayout.Group group )
	{
		using var stream = mount.OpenMapFile( group.File );
		var bytes = group.Record.Read( stream );
		var poses = CityLayout.Instances( bytes );
		var name = BigArchive.Open( bytes ).Keys.FirstOrDefault( x => x.EndsWith( ".big" ) );
		var root = Container( name ?? "Textures" );
		clusters.Add( group, root );
		if ( name is null || poses.Length == 0 ) return;

		bool solid = !name.StartsWith( "veg_" ) && !name.StartsWith( "blood_" );
		if ( !props.TryGetValue( name, out var model ) )
		{
			local = new MapTextures();
			Previews( bytes );
			var batch = new MapModelLoader();
			foreach ( var mesh in MapGeometry.Read( bytes, true ) ) batch.Add( mesh, Placement.Identity );
			model = batch.Build( $"{mount.Ident}_prop_{props.Count}", materials, solid );
			local = null;
			props[name] = model;
		}

		if ( model is null ) return;
		if ( solid )
		{
			foreach ( var pose in poses )
				MapModelLoader.Place( root, name, model, pose with { Position = pose.Position - start } );
		}
		else
		{
			var visual = root.AddComponent<StandSection>();
			visual.Model = model;
			visual.Instances = poses.Select( p => new Transform( p.Position - start, p.Rotation, p.Scale ) ).ToArray();
		}
		root.Enabled = true;
	}
}

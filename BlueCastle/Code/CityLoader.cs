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
	Vector3[] museumDoors;
	// Include the hotel facade visible from the free-roam start.
	const float Detail = 76 * Placement.Inches;
	const float PropRange = 64 * Placement.Inches;
	const float Margin = 18 * Placement.Inches;
	readonly Dictionary<int, GameObject> skyline = new();
	readonly Dictionary<int, GameObject> nearby = new();
	readonly Dictionary<CityLayout.Group, GameObject> clusters = new();
	readonly Dictionary<string, Model> props = new();
	readonly Queue<Action> queue = new();
	readonly Dictionary<string, Model> objects = new();
	readonly Dictionary<string, (Model Panel, Vector3 Pivot)> secondLeaves = new();
	readonly HashSet<CityObjects.Instance> cleared = new();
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
		// A shutter and the door it covers can belong to adjacent cells.
		museumDoors = districts.Values.SelectMany( group => group )
			.Where( x => x.Door && x.Source.Name == "grand_door_d" )
			.Select( x => x.Pose.Position ).ToArray();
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
		var camera = MapLoader.View( Scene );
		if ( camera.IsValid() )
		{
			var point = WorldTransform.PointToLocal( camera.WorldPosition ) + start;
			if ( (point - focus).Length > 12 * Placement.Inches ) Schedule( point );
		}

		var timer = Stopwatch.StartNew();
		while ( queue.Count > 0 && timer.ElapsedMilliseconds < 7 ) queue.Dequeue()();
	}

	void Schedule( Vector3 center )
	{
		focus = center;
		// Keep the last district when a saved editor viewport is far
		// above the skyline. There is nothing to stream around it.
		if ( Scene.IsEditor && !city.Zones.Any( z => !z.Horizon && z.Distance( center ) <= Detail ) ) return;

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
		MapModelLoader displays = null;
		var shift = Placement.Identity with { Position = -start };
		using var stream = mount.OpenMapFile( parts[0].File );
		local = new MapTextures();
		foreach ( var group in parts )
		{
			var bytes = group.Record.Read( stream );
			Previews( bytes );
			foreach ( var mesh in MapGeometry.Read( bytes, true ) )
			{
				// Allow Use through the refrigerator panes in front of the
				// ham, bacon and juice. The panes stay visible, and the
				// shelves, frames and shop windows stay solid.
				if ( full && zone.Number is 38 or 310 )
				{
					bool Display( Draw d ) => d.Texture == "$glass" && (zone.Number == 38
						? d.Shape == "z38_glass_015Shape"
						: d.Shape is "z0328_00105Shape" or "z0328_00110Shape");
					var front = mesh.Draws.FindAll( Display );
					if ( front.Count > 0 )
					{
						displays ??= new MapModelLoader();
						displays.Add( mesh with { Draws = front }, shift );
						mesh.Draws.RemoveAll( Display );
					}
				}
				if ( !full && zone.PartialSkyline ) mesh.Draws.RemoveAll( d => !zone.SkylineShape( d.Shape ) );
				if ( zone.Number is 84 or 5001 or 5002 )
				{
					batch.Add( mesh, shift, ( draw, _, point ) =>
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
		if ( displays is not null )
		{
			var panes = displays.Build( $"{mount.Ident}_case_{serial++}", materials, false );
			MapModelLoader.Place( root, "Display glass", panes, Placement.Identity, false );
		}
		local = null;
		MapModelLoader.Place( root, name, model, Placement.Identity, full );
		root.Enabled = true;
		return root;
	}

	// A bench and a bin form a barricade in Episode 2. The original
	// movable furniture would otherwise seal the door permanently.
	void AttachBarricade( Dictionary<CityObjects.Instance, GameObject> parts )
	{
		foreach ( var (item, panel) in parts )
		{
			if ( item.Source.Name != "comm_door_s" ) continue;
			var door = panel.GetComponent<ShopDoor>( true );
			if ( !door.IsValid() ) continue;
			var bench = parts.Keys.FirstOrDefault( x => x.Source.Name == "benchwood" &&
				x.Pose.Position.Distance( item.Pose.Position ) < 48 );
			if ( bench == default ) continue;
			var bin = parts.Keys.FirstOrDefault( x => x.Source.Name == "plastic_bin" &&
				x.Pose.Position.Distance( bench.Pose.Position ) < 36 );
			if ( bin == default ) continue;
			var seat = parts[bench];
			var container = parts[bin];
			door.ClearBarricade = () =>
			{
				cleared.Add( bench );
				cleared.Add( bin );
				seat.Destroy();
				container.Destroy();
			};
		}
	}

	// In the four STR layouts the parking gate is embedded in solid
	// concrete. Check the span so ordinary roadside blocks never lock
	// a gate. Keep the model and its collision, without a Use prompt.
	static bool IsSealed( List<CityObjects.Instance> items, Placement pose, BBox bounds )
	{
		bool Blocked( float along )
		{
			var point = pose.Transform( new Vector3( 0, along, 0 ) );
			return items.Any( x => x.Source.Name == "cement_barrier" && x.Pose.Position.Distance( point ) < 48 );
		}

		return Blocked( bounds.Mins.y ) && Blocked( bounds.Center.y ) && Blocked( bounds.Maxs.y );
	}

	void Populate( CityObjects.Cell cell )
	{
		var root = Container( $"District {cell.X}, {cell.Y}" );
		active.Add( cell, root );
		var parts = Layout == "episode_2" ? new Dictionary<CityObjects.Instance, GameObject>() : null;
		ShopDoor pendingGate = null;
		List<Vector3> missionDoors = null;
		foreach ( var item in districts[cell] )
		{
			var source = item.Source;
			var position = item.Pose.Position;
			// Use the museum's raised shutter pose at both public entrances.
			// Earlier chapters place both poses on top of the same doors.
			if ( source.Name == "door_museum_shutter" && museumDoors.Any( door =>
				door.Distance( position ) < 150 && MathF.Abs( door.z - position.z ) < 6 ) )
			{
				position += Vector3.Up * 158;
				if ( districts[cell].Any( x => x.Source.Name == source.Name && x.Pose.Position.Distance( position ) < 6 ) ) continue;
			}
			if ( parts is not null && cleared.Contains( item ) ) continue;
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
			var pose = item.Pose with { Position = position - start };
			// Episode 4 layers a second panel over a door in South Almuda
			// with the hinge at the other end. Compare the centers since
			// both origins are valid placements in other layouts.
			if ( item.Door && source.Name == "mission_comm_door_s" && model is not null )
			{
				var center = pose.Transform( model.Bounds.Center );
				missionDoors ??= new List<Vector3>();
				if ( missionDoors.Any( p => p.Distance( center ) < 1 ) ) continue;
				missionDoors.Add( center );
			}
			// Bodies on the ground and sub-inch projectile placeholders
			// can block doorways if treated as solid scenery.
			bool prone = source.Name.StartsWith( "corpse_" ) && source.Name.Contains( "_onground" );
			bool solid = !prone && source.Name != "blank_projectile";
			var go = MapModelLoader.Place( root, source.Name, model, pose, solid );
			if ( go is null ) continue;
			if ( parts is not null && source.Name is "comm_door_s" or "benchwood" or "plastic_bin" ) parts[item] = go;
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
			if ( source.Name == "gate_policeparkade" && IsSealed( districts[cell], item.Pose, model.Bounds ) ) continue;
			var left = ShopDoor.Attach( go, model );
			// At a double parking gate, both sliding panels are anchored
			// at the seam. They must slide away from one another.
			if ( source.Name == "gate_policeparkade" )
			{
				if ( pendingGate.IsValid() && pendingGate.LocalPosition.Distance( go.LocalPosition ) < 8 &&
					Vector3.Dot( pendingGate.LocalRotation.Right, go.LocalRotation.Right ) < -0.99f )
				{
					pendingGate.Travel = -pendingGate.Travel;
					left.Travel = -left.Travel;
					pendingGate.Partner = left;
					left.Partner = pendingGate;
					pendingGate = null;
				}
				else pendingGate = left;
			}
			if ( secondLeaves.TryGetValue( source.Name, out var other ) && other.Panel is not null )
			{
				var rightPose = pose with { Position = pose.Transform( other.Pivot ) };
				var right = ShopDoor.Attach( MapModelLoader.Place( root, source.Name, other.Panel, rightPose ), other.Panel );
				left.Partner = right;
				right.Partner = left;
			}
		}
		root.Enabled = true;
		if ( parts?.Count > 0 ) AttachBarricade( parts );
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
			{
				// The South Almuda prototypes also place a working door at
				// this hinge. Only use the fixed panel in the other layouts.
				if ( name == "soulmate_door_pc_s.big" && districts.TryGetValue( CityObjects.Cell.From( pose.Position ), out var items ) &&
					items.Any( x => x.Door && x.Source.Name == "soulmate_door_s" && x.Pose.Position.Distance( pose.Position ) < 1 ) )
					continue;

				MapModelLoader.Place( root, name, model, pose with { Position = pose.Position - start } );
			}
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

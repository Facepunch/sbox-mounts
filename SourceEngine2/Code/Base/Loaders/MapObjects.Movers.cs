using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Entry = Sandbox.MapLoader.ObjectEntry;

namespace SourceEngine2.Base;

sealed partial class MapObjects
{
	readonly List<(Entry Entity, GameObject Object)> movers = [];

	public void AddMover( Entry entity, GameObject go ) => movers.Add( (entity, go) );

	MoverTrigger CreateTrigger( GameObject world, Entry source )
	{
		if ( source.GetValue<bool>( "startdisabled" ) || source.GetResource<Model>( "model" ) is not { IsError: false, Physics: not null } model ) return null;
		var go = new GameObject( world, true, source.TypeName ) { LocalTransform = source.Transform };
		var collider = go.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.IsTrigger = true;
		Network( go );
		return go.AddComponent<MoverTrigger>();
	}

	void ConnectMovers( GameObject world, IReadOnlyList<Entry> entities )
	{
		var paths = new Dictionary<string, Entry>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entity in entities )
			if ( entity.TypeName is "path_mover" or "path_track" && !string.IsNullOrEmpty( entity.TargetName ) )
				paths.TryAdd( entity.TargetName, entity );

		foreach ( var (entity, go) in movers )
		{
			if ( entity.TypeName == "func_tracktrain" )
			{
				ConnectTrain( world, entity, go, paths );
				continue;
			}
			if ( !entity.GetValue<bool>( "starts_moving" ) || entity.GetString( "path_name" ) is not string name ||
				!paths.TryGetValue( name, out var path ) || ReadPath( path ) is not { Length: > 0 } spline ) continue;

			var mover = go.AddComponent<PathMover>();
			mover.Routes = [spline];
			mover.Orient = entity.GetValue<int>( "orientation_update" ) != 0;
			mover.StartMoving = true;
			if ( entity.GetValue<bool>( "starts_at_closest_point" ) )
				mover.StartDistance = spline.SampleAtClosestPosition( go.LocalPosition ).Distance;

			// Coupled cars travel at the lead mover's speed, maintaining their authored spacing.
			var lead = entity;
			for ( int i = 0; i < movers.Count && lead.GetString( "follow_other_mover_entity" ) is { Length: > 0 } next; i++ )
			{
				var car = movers.FindIndex( x => x.Entity.TargetName == next );
				if ( car < 0 ) break;
				lead = movers[car].Entity;
			}
			mover.Speed = lead.GetValue( "speed", 100f );
			Network( go );
		}
	}

	static Spline ReadPath( Entry path )
	{
		if ( path.GetString( "pathNodes" ) is not string value ) return null;
		float[][] nodes;
		try { nodes = JsonSerializer.Deserialize<float[][]>( value, new JsonSerializerOptions { AllowTrailingCommas = true } ); }
		catch ( JsonException ) { return null; }
		if ( nodes is not { Length: >= 2 } ) return null;
		var spline = new Spline();
		foreach ( var node in nodes )
		{
			if ( node is not { Length: >= 9 } ) return null;
			spline.AddPoint( new Spline.Point
			{
				Position = path.Transform.PointToWorld( new Vector3( node[0], node[1], node[2] ) ),
				In = path.Rotation * new Vector3( node[3], node[4], node[5] ),
				Out = path.Rotation * new Vector3( node[6], node[7], node[8] ),
				Mode = Spline.HandleMode.Split
			} );
		}
		spline.IsLoop = path.GetValue<bool>( "closed_loop" );
		return spline;
	}

	// Track trains can be parked without a target until a case selects a route.
	void ConnectTrain( GameObject world, Entry train, GameObject go, Dictionary<string, Entry> paths )
	{
		var routes = new List<Spline>();
		AddRoute( train.GetString( "target" ) );
		var inputs = outputs.Where( x => x.Target == train.TargetName ).ToArray();
		foreach ( var input in inputs )
			if ( input.Input == "TeleportToPathNode" ) AddRoute( input.Parameter );
		if ( routes.Count == 0 ) return;

		var mover = go.AddComponent<PathMover>();
		mover.Routes = routes.ToArray();
		mover.Speed = train.GetValue( "startspeed", train.GetValue<float>( "speed" ) );
		mover.Orient = (train.GetValue<int>( "spawnflags" ) & 1) == 0;
		mover.StartMoving = !string.IsNullOrEmpty( train.GetString( "target" ) ) && mover.Speed > 0;
		Network( go );

		foreach ( var command in inputs.Where( x => x.Input == "StartForward" ) )
		{
			var source = command.Source;
			if ( source.TypeName == "logic_timer" )
			{
				var repeat = source.GetValue<float>( "refiretime" );
				mover.RepeatDelay = source.GetValue<bool>( "userandomtime" )
					? new Vector2( source.GetValue<float>( "lowerrandombound" ), source.GetValue<float>( "upperrandombound" ) )
					: new Vector2( repeat );
				continue;
			}

			if ( source.TypeName != "logic_relay" ) continue;
			foreach ( var link in outputs )
			{
				if ( link.Target != source.TargetName || link.Input != "Trigger" || link.Source.TypeName != "trigger_once" ) continue;
				if ( CreateTrigger( world, link.Source ) is not { } sensor ) continue;
				sensor.Mover = mover;
				sensor.Delay = command.Delay + link.Delay;
			}
		}

		void AddRoute( string name )
		{
			if ( string.IsNullOrEmpty( name ) || !paths.ContainsKey( name ) ) return;
			var path = new Spline();
			var pathStart = name;
			var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			while ( !string.IsNullOrEmpty( name ) && paths.TryGetValue( name, out var node ) && visited.Add( name ) )
			{
				path.AddPoint( new Spline.Point { Position = node.Position, Mode = Spline.HandleMode.Linear } );
				if ( outputs.Any( x => x.Source.TargetName == name && x.Event == "OnPass" && x.Input == "Stop" && x.Target == train.TargetName ) ) break;
				name = node.GetString( "target" );
				path.IsLoop = name == pathStart;
			}
			if ( path.PointCount >= 2 && path.Length > 0 ) routes.Add( path );
		}
	}
}

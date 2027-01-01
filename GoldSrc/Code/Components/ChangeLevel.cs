namespace GoldSrc.Maps;

public sealed class TransitionVolume : MapEntity
{
	[Property] public BBox Bounds { get; set; }
}

public sealed class Landmark : MapEntity
{
	internal void Arrived( string target, float delay )
	{
		if ( string.IsNullOrEmpty( target ) ) return;
		// The transition waits once on arrival and once more before firing its target.
		var pending = DelayedUse.Schedule( Map, target, UseType.Toggle, null, delay * 2, null, 0 );
		pending.WorldPosition = WorldPosition;
		if ( delay == 0 ) pending.Activator = pending.GameObject;
	}
}

public sealed class ChangeLevel : MapEntity, Component.ITriggerListener
{
	[Property] public string Destination { get; set; }
	[Property] public string LandmarkName { get; set; }
	[Property] public string ChangeTargetName { get; set; }
	[Property] public float ChangeDelay { get; set; }
	/// <summary>Set by a game that changes level itself. Called on the host with the activator; false refuses this use.</summary>
	public System.Func<GameObject, bool> Requested { get; set; }
	private bool _changing;

	static BBox Hull( PlayerController player ) => new BBox( new Vector3( -player.BodyRadius, -player.BodyRadius, 0 ),
		new Vector3( player.BodyRadius, player.BodyRadius, player.CurrentHeight ) ).Transform( player.WorldTransform );

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( other.GetComponentInParent<PlayerController>() is {} player ) Trigger( player.GameObject );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || _changing || !CanTrigger || string.IsNullOrEmpty( Destination ) ) return;
		if ( Requested is not null )
		{
			if ( !Requested( activator ) ) return;
			_changing = true;
			Fire( OnTrigger, activator );
			return;
		}
		var instance = Map.GetComponentInParent<MapInstance>();
		if ( !instance.IsValid() || !instance.IsLoaded ) return;
		var player = activator.IsValid() ? activator.GetComponentInParent<PlayerController>() : null;
		player ??= Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !player.IsValid() || player.GetComponentInChildren<CampaignTransition>().IsValid() ) return;

		var named = Map.FindAll( LandmarkName ).ToArray();
		var volumes = named.OfType<TransitionVolume>().Select( v => v.Bounds.Transform( v.WorldTransform ) ).ToArray();
		bool InTransition( BBox bounds ) => volumes.Length == 0 || volumes.Any( v => v.Overlaps( bounds ) );
		if ( !InTransition( Hull( player ) ) ) return;

		_changing = true;
		if ( !MapState.SoloCampaign )
		{
			Fire( OnTrigger, activator );
			LaunchArguments.Map = Destination;
			Game.Load( Game.Ident, keepClients: true );
			return;
		}

		var landmark = named.OfType<Landmark>().FirstOrDefault();
		var worldPath = (Map.SourceMount?.GetByPath( Destination ) as BspSceneLoader)?.WorldPath ?? Destination;
		if ( !landmark.IsValid() || SceneFile.Load( worldPath ) is null ||
			!Sandbox.Mounting.MountUtility.TryParse( Destination, out var ident ) ||
			Sandbox.Mounting.Directory.Get( ident )?.GetByPath( worldPath ) is not MapLoader nextMap || !nextMap.HasLandmark( LandmarkName ) )
		{
			Log.Warning( $"Cannot transition to {Destination} at landmark {LandmarkName}. Keeping {instance.MapName} loaded." );
			_changing = false;
			return;
		}
		if ( !Map.SaveTransition( out var checkpoint ) )
		{
			Log.Warning( $"Could not save the campaign before loading {Destination}." );
			_changing = false;
			return;
		}
		var visibility = Map.VisibilityAt( landmark.WorldPosition );
		bool CanCross( MapEntity entity )
		{
			var bounds = entity.GameObject.GetBounds();
			return InTransition( bounds ) && (visibility?.Contains( bounds.Transform( Map.WorldTransform.ToLocal( global::Transform.Zero ) ) ) ?? true);
		}

		var checkpoints = instance.GetComponent<CheckpointLoader>();
		var source = Map.CampaignMapPath;
		var trains = Map.Entities.OfType<TrackTrain>().Where( t => t.IsValid() && t.Active && !t.GameObject.IsDestroyed && !string.IsNullOrEmpty( t.GlobalName ) ).ToArray();
		foreach ( var train in trains ) checkpoints.TrainMaps.TryAdd( train.GlobalName, source );
		var crossing = trains.Where( CanCross ).Select( t => t.CaptureTransfer( landmark ) ).Where( t => t is not null ).ToArray();
		var holder = new GameObject( player.GameObject, true, "Campaign transition" );
		holder.Flags |= GameObjectFlags.NotSaved;
		var transition = holder.AddComponent<CampaignTransition>();
		var actors = Map.Entities.OfType<Monster>()
			.Where( a => a.IsValid() && a.Npc.IsValid() && a.Npc.Health > 0 )
			.Where( CanCross )
			.Select( a => (Source: a, Actor: a.PrepareTransfer( holder, Map.CampaignMapPath ), Offset: a.WorldPosition - landmark.WorldPosition, a.WorldRotation) ).ToArray();
		var offset = player.WorldPosition - landmark.WorldPosition;
		var globals = Map.Globals;
		var eye = player.EyeAngles;
		var velocity = player.Body.Velocity;
		var name = LandmarkName;
		var target = ChangeTargetName;
		var delay = ChangeDelay;
		var destination = Destination;

		Fire( OnTrigger, activator );
		var outgoingStates = globals.ToArray();
		var history = checkpoints.VisitedMaps;
		var outgoingMap = Map.CaptureCheckpoint( departing: actors.Select( a => a.Source ).ToHashSet() );
		transition.Begin( instance, worldPath, name, checkpoint, next =>
		{
			if ( history.TryGetValue( destination, out var previous ) )
			{
				var returning = actors.Where( a => a.Actor.SourceMap == destination ).Select( a => a.Actor.SourceIndex ).ToHashSet();
				next.Map.RestoreCheckpoint( null, previous, returning );
			}
			foreach ( var pair in outgoingStates ) next.Map.SetGlobal( pair.Key, pair.Value );
			foreach ( var actor in actors ) actor.Actor.Arrive( next, destination, actor.Offset, actor.WorldRotation );
			foreach ( var train in crossing )
				if ( train.Arrive( next ) ) checkpoints.TrainMaps[train.Name] = destination;
			checkpoints.ApplyTrainLocations( next.Map );
			if ( !player.IsValid() ) return;
			player.WorldPosition = next.WorldPosition + offset;
			player.EyeAngles = eye;
			player.Body.Velocity = velocity;
			player.Transform.ClearInterpolation();
			next.Arrived( target, delay );
			history.Remove( destination );
			history[source] = outgoingMap;
		} );
	}
}

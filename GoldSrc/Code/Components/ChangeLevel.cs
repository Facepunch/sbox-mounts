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
		var output = Map.BuildOutput( target, delay: delay );
		if ( output is null ) return;

		// fireanddie waits changedelay after restore, then SUB_UseTargets applies the delay again.
		var go = new GameObject( true, "fireanddie" ) { Parent = Map.GameObject, WorldPosition = WorldPosition };
		var pending = go.AddComponent<DelayedUse>();
		pending.Map = Map;
		pending.Target = target;
		pending.FireAt = Time.Now + delay;
		pending.Activator = delay == 0 ? go : null;
		pending.OnTrigger = output;
		Map.Entities.Add( pending );
	}
}

public sealed class ChangeLevel : MapEntity, Component.ITriggerListener
{
	[Property] public string Destination { get; set; }
	[Property] public string LandmarkName { get; set; }
	[Property] public string ChangeTargetName { get; set; }
	[Property] public float ChangeDelay { get; set; }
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
		if ( !landmark.IsValid() || SceneFile.Load( Destination ) is null ||
			!Sandbox.Mounting.MountUtility.TryParse( Destination, out var ident ) ||
			Sandbox.Mounting.Directory.Get( ident )?.GetByPath( Destination ) is not MapLoader nextMap || !nextMap.HasLandmark( LandmarkName ) )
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
		// Global tracktrains continue on the overlapping track in the next BSP. Their
		// configured starting node is only for entering that map directly.
		var trains = Map.Entities.OfType<TrackTrain>()
			.Where( t => t.IsValid() && !t.NoRotation && !string.IsNullOrEmpty( t.GlobalName ) && InTransition( t.GameObject.GetBounds() ) )
			.Select( t => (t.GlobalName, Offset: t.WorldPosition - landmark.WorldPosition, t.WorldRotation, t.Speed) ).ToArray();
		var visibility = Map.VisibilityAt( landmark.WorldPosition );
		var holder = new GameObject( player.GameObject, true, "Campaign transition" );
		holder.Flags |= GameObjectFlags.NotSaved;
		var transition = holder.AddComponent<CampaignTransition>();
		var actors = Map.Entities.OfType<Monster>()
			.Where( a => a.IsValid() && a.Npc.IsValid() && a.Npc.Health > 0 )
			.Where( a =>
			{
				var bounds = a.GameObject.GetBounds();
				return InTransition( bounds ) && (visibility?.Contains( bounds.Transform( Map.WorldTransform.ToLocal( global::Transform.Zero ) ) ) ?? true);
			} )
			.Select( a => (Actor: a.PrepareTransfer( holder, instance.MapName ), Offset: a.WorldPosition - landmark.WorldPosition, a.WorldRotation) ).ToArray();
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
		transition.Begin( instance, destination, name, checkpoint, next =>
		{
			foreach ( var pair in outgoingStates ) next.Map.SetGlobal( pair.Key, pair.Value );
			foreach ( var actor in actors ) actor.Actor.Arrive( next, destination, actor.Offset, actor.WorldRotation );
			foreach ( var train in trains )
			{
				var replacement = next.Map.Entities.OfType<TrackTrain>().FirstOrDefault( t => t.GlobalName == train.GlobalName && !t.NoRotation );
				replacement?.ResumeTrack( next.WorldPosition + train.Offset, train.WorldRotation, train.Speed );
			}
			if ( !player.IsValid() ) return;
			player.WorldPosition = next.WorldPosition + offset;
			player.EyeAngles = eye;
			player.Body.Velocity = velocity;
			player.Transform.ClearInterpolation();
			next.Arrived( target, delay );
		} );
	}
}

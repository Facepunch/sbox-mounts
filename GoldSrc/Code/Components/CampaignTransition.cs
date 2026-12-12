using System;
using System.Threading.Tasks;

namespace GoldSrc.Maps;

[Hide]
public sealed class CampaignTransition : Component, IScenePhysicsEvents
{
	internal const string RecoveryPath = "goldsrc/checkpoints/changelevel.sav";

	private bool _physicsReady;
	void IScenePhysicsEvents.PostPhysicsStep() => _physicsReady = true;

	internal async void Begin( MapInstance instance, string destination, string landmark, string checkpoint, Action<Landmark> arrive )
	{
		var scene = Scene;
		var source = instance.MapName;
		var scale = scene.TimeScale;
		var wasVisible = LoadingScreen.IsVisible;
		var player = GetComponentInParent<PlayerController>();
		var driver = player?.GetComponent<TrainDriver>();
		var drivenTrain = driver?.Train?.GlobalName;
		try
		{
			LoadingScreen.IsVisible = true;
			scene.TimeScale = 0;
			try
			{
				var state = await LoadWorld( instance, destination );
				var next = state.FindAll( landmark ).OfType<Landmark>().FirstOrDefault();
				if ( !next.IsValid() ) throw new InvalidOperationException( $"Missing destination landmark {landmark}" );
				arrive( next );
				await PrepareNavigation( state );
			}
			catch ( Exception error ) when ( instance.IsValid() && IsValid )
			{
				Log.Warning( error, $"Returning to {source} after a failed transition to {destination}" );
				var old = await LoadWorld( instance, source );
				old.RestoreCheckpoint( RecoveryPath, checkpoint );
				await PrepareNavigation( old );
			}

			// Establish the arrival's trigger contacts before accepting another crossing.
			_physicsReady = false;
			scene.TimeScale = scale;
			while ( scale > 0 && !_physicsReady ) await Task.FrameEnd();
			// Let the controller, camera modifiers and attached viewmodel compose at the new position
			// before revealing the world. The first tick may still have interpolated eye height.
			await Task.FrameEnd();
			if ( driver.IsValid() && !string.IsNullOrEmpty( drivenTrain )
				&& player.GroundObject.IsValid() && player.GroundObject.GetComponentInParent<TrackTrain>() is { } train
				&& train.GlobalName == drivenTrain && train.OnControls( player.GameObject ) )
				driver.Train = train;
			RealTimeSince settling = 0;
			while ( player.IsValid() && player.UseCameraControls && !player.ThirdPerson && scene.Camera.IsValid()
				&& scene.Camera.View.Position.DistanceSquared( player.EyePosition ) > 1f && settling < 0.5f )
				await Task.FrameEnd();
		}
		catch ( OperationCanceledException ) when ( !IsValid || !scene.IsValid() ) { }
		catch ( Exception e ) { Log.Warning( e, $"Map transition failed. Recovery save: {RecoveryPath}" ); }
		finally
		{
			if ( scene.IsValid() ) scene.TimeScale = scale;
			if ( scene == Game.ActiveScene ) LoadingScreen.IsVisible = wasVisible;
			if ( IsValid ) GameObject.Destroy();
		}
	}

	private async Task PrepareNavigation( MapState state )
	{
		while ( Scene.NavMesh.IsGenerating ) await Task.Frame();
		if ( !await state.PrepareNavigation() )
			Log.Warning( "Map loaded with incomplete NPC navigation." );
	}

	private async Task<MapState> LoadWorld( MapInstance instance, string map )
	{
		// Change maps at the start of a frame, outside the outgoing trigger's physics callback.
		await Task.Frame();
		instance.UnloadMap();
		instance.MapName = map;
		await Task.FrameEnd();
		while ( instance.GameObject.Flags.Contains( GameObjectFlags.Loading ) ) await Task.Frame();
		var state = instance.GetComponentInChildren<MapState>();
		if ( !instance.IsLoaded || instance.MapName != map || !state.IsValid() || state.GetComponent<Collider>() is not { Active: true } )
			throw new InvalidOperationException( $"Map collision unavailable for {map}" );
		// Restored values must be applied after the new map entities initialize.
		while ( state.IsValid() && !state.HasStarted ) await Task.FrameEnd();
		return state;
	}
}

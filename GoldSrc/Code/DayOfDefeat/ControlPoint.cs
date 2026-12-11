using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

public enum ObjectiveTeam
{
	Neutral,
	Allies,
	Axis
}

[Title( "Day of Defeat Control Point" ), Category( "Day of Defeat" )]
public sealed class ControlPoint : MapEntity
{
	public sealed class TeamState
	{
		public Model Model { get; set; }
		public int BodyGroup { get; set; }
		public SoundEvent CaptureSound { get; set; }
		public Doo Output { get; set; }
	}

	[Property] public TeamScore Score { get; set; }
	[Property] public string Group { get; set; }
	[Property] public int TeamPoints { get; set; }
	[Property] public bool AllowAlliesTouch { get; set; } = true;
	[Property] public bool AllowAxisTouch { get; set; } = true;
	[Property] public TeamState Neutral { get; set; }
	[Property] public TeamState Allies { get; set; }
	[Property] public TeamState Axis { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnOwnerChanged ) )] int OwnerValue { get; set; }
	[Property]
	public ObjectiveTeam Owner
	{
		get => (ObjectiveTeam)OwnerValue;
		set => OwnerValue = (int)value;
	}

	TimeUntil _nextTouchCapture;
	ObjectiveTeam _initialOwner;

	internal bool CanCaptureFrom( GameObject activator ) => Active && CanTrigger && IsMasterTriggered( activator );

	internal void Capture( ObjectiveTeam team, GameObject activator )
	{
		if ( !Networking.IsHost || !CanTrigger || !IsMasterTriggered( activator ) ) return;
		_nextTouchCapture = 1;
		Owner = team;
		var state = State( team );
		if ( state?.CaptureSound is { } sound ) Sound.Play( sound, WorldPosition );
		Fire( state?.Output, activator );
		if ( team != ObjectiveTeam.Neutral ) (Score ?? Map.GetComponent<TeamScore>())?.Award( team, TeamPoints );
		var masters = Map.Entities.OfType<ControlPointMaster>().Where( master => master.Group == Group ).ToArray();
		foreach ( var master in masters )
		{
			if ( master.IsValid() ) master.Captured( team, TeamPoints, activator );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !CanTrigger || !RoundState.IsPlaying( Map ) || _nextTouchCapture > 0 ||
			(!AllowAlliesTouch && !AllowAxisTouch) ) return;

		foreach ( var participant in Scene.GetAllComponents<DayOfDefeatPlayer>() )
		{
			var allowed = participant.Team switch
			{
				ObjectiveTeam.Allies => AllowAlliesTouch,
				ObjectiveTeam.Axis => AllowAxisTouch,
				_ => false
			};
			if ( !allowed || participant.Team == Owner ||
				participant.GetComponent<PlayerController>() is not { Active: true } player ||
				MapState.PlayerVitals( player ) is not { Health: > 0 } ) continue;

			// The stock flag models have zero-sized collision bounds. GoldSrc pads both
			// entities' bounds by one unit before checking their overlap.
			var body = player.BodyBox( System.MathF.Abs( player.WorldTransform.UniformScale ) ).Grow( 2 );
			if ( !body.Contains( WorldPosition - player.WorldPosition ) || !CanCaptureFrom( player.GameObject ) ) continue;

			Capture( participant.Team, player.GameObject );
			return;
		}
	}

	protected override void OnStart()
	{
		_initialOwner = Owner;
		UpdateModel();
	}

	internal void ResetRound()
	{
		Owner = _initialOwner;
		_nextTouchCapture = 0;
	}

	void OnOwnerChanged( int previous, int current ) => UpdateModel();

	TeamState State( ObjectiveTeam team ) => team switch
	{
		ObjectiveTeam.Allies => Allies,
		ObjectiveTeam.Axis => Axis,
		_ => Neutral
	};

	void UpdateModel()
	{
		if ( !Renderer.IsValid() ) return;
		var state = State( Owner );
		Renderer.Model = state?.Model;
		Renderer.Enabled = Renderer.Model.IsValid();
		if ( Renderer.Enabled && Renderer.Model.Parts.All.Count > 0 )
			Renderer.SetBodyGroup( 0, state.BodyGroup );
	}
}

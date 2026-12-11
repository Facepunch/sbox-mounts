using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Title( "Day of Defeat Capture Area" ), Category( "Day of Defeat" )]
public sealed class CaptureArea : MapEntity
{
	public sealed class TeamRules
	{
		public bool CanCapture { get; set; } = true;
		public int PlayersRequired { get; set; } = 1;
		public Doo OnStart { get; set; }
		public Doo OnBreak { get; set; }
		public Doo OnComplete { get; set; }
	}

	[Property] public BBox Bounds { get; set; }
	[Property] public ControlPoint Point { get; set; }
	[Property] public TeamRules Allies { get; set; } = new();
	[Property] public TeamRules Axis { get; set; } = new();
	[Property] public float CaptureTime { get; set; } = 5;
	[Property] public string RequiredObjectGroup { get; set; }
	[Property] public string HudSprite { get; set; }
	[Sync( SyncFlags.FromHost )] int CapturingTeamValue { get; set; }
	[Property]
	public ObjectiveTeam CapturingTeam
	{
		get => (ObjectiveTeam)CapturingTeamValue;
		private set => CapturingTeamValue = (int)value;
	}

	ObjectiveTeam _owner;
	GameObject _capturer;
	TimeUntil _nextCheck, _captureComplete;
	readonly List<DayOfDefeatPlayer> _carriers = [];

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !CanTrigger || !RoundState.IsPlaying( Map ) || _nextCheck > 0 ) return;
		_nextCheck = 0.1f;

		if ( Point.IsValid() && !Point.Active )
		{
			BreakCapture();
			return;
		}

		var bounds = Bounds.Transform( WorldTransform );
		var alliedCount = 0;
		var axisCount = 0;
		var requiresObject = !string.IsNullOrEmpty( RequiredObjectGroup );
		_carriers.Clear();
		GameObject ally = null, axis = null;
		foreach ( var participant in Scene.GetAllComponents<DayOfDefeatPlayer>() )
		{
			if ( participant.Team is not (ObjectiveTeam.Allies or ObjectiveTeam.Axis) ||
				participant.GetComponent<PlayerController>() is not { Active: true } player ||
				MapState.PlayerVitals( player ) is not { Health: > 0 } ||
				!OverlapsPlayer( bounds, player ) ||
				!IsMasterTriggered( player.GameObject ) || (Point.IsValid() && !Point.CanCaptureFrom( player.GameObject )) ) continue;

			if ( requiresObject )
			{
				if ( participant.CarriedObjective is not { IsValid: true } item ||
					item.Carrier != participant || item.Group != RequiredObjectGroup ) continue;
				_carriers.Add( participant );
			}

			if ( participant.Team == ObjectiveTeam.Allies )
			{
				alliedCount++;
				ally ??= player.GameObject;
			}
			else
			{
				axisCount++;
				axis ??= player.GameObject;
			}
		}

		var owner = Point.IsValid() ? Point.Owner : _owner;
		var team = ObjectiveTeam.Neutral;
		if ( owner != ObjectiveTeam.Allies && axisCount == 0 && ally.IsValid() && Allies.CanCapture && alliedCount >= Allies.PlayersRequired )
			team = ObjectiveTeam.Allies;
		else if ( owner != ObjectiveTeam.Axis && alliedCount == 0 && axis.IsValid() && Axis.CanCapture && axisCount >= Axis.PlayersRequired )
			team = ObjectiveTeam.Axis;

		if ( CapturingTeam != team && CapturingTeam != ObjectiveTeam.Neutral ) BreakCapture();
		if ( team == ObjectiveTeam.Neutral || !CanTrigger ) return;

		var activator = team == ObjectiveTeam.Allies ? ally : axis;
		var rules = Rules( team );
		if ( CapturingTeam != team )
		{
			CapturingTeam = team;
			_capturer = activator;
			_captureComplete = CaptureTime;
			Fire( rules.OnStart, activator );
		}
		else if ( _captureComplete <= 0 )
		{
			CapturingTeam = ObjectiveTeam.Neutral;
			_capturer = null;
			_owner = team;
			Fire( rules.OnComplete, activator );
			foreach ( var participant in _carriers )
				if ( participant.IsValid() && participant.Team == team && participant.CarriedObjective is { IsValid: true } item )
					item.Consume( participant );
			if ( Point.IsValid() && Point.Owner != team ) Point.Capture( team, activator );
		}
	}

	TeamRules Rules( ObjectiveTeam team ) => team == ObjectiveTeam.Allies ? Allies : Axis;

	internal bool ShowsHintTo( DayOfDefeatPlayer participant, PlayerController player ) =>
		Active && CanTrigger && Rules( participant.Team ).CanCapture &&
		(!Point.IsValid() || Point.Active) && IsMasterTriggered( participant.GameObject ) &&
		OverlapsPlayer( Bounds.Transform( WorldTransform ), player );

	static bool OverlapsPlayer( BBox bounds, PlayerController player ) =>
		bounds.Overlaps( player.BodyBox( System.MathF.Abs( player.WorldTransform.UniformScale ) ) + player.WorldPosition );

	internal void ResetRound()
	{
		CapturingTeam = _owner = ObjectiveTeam.Neutral;
		_capturer = null;
		_carriers.Clear();
	}

	void BreakCapture()
	{
		if ( CapturingTeam == ObjectiveTeam.Neutral ) return;
		var rules = Rules( CapturingTeam );
		var activator = _capturer;
		CapturingTeam = ObjectiveTeam.Neutral;
		_capturer = null;
		Fire( rules.OnBreak, activator );
	}
}

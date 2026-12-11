using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

[Hide]
public sealed class RoundState : Component
{
	enum Phase
	{
		Playing,
		Ending,
		Starting
	}

	const float StartDelay = 5f;

	[Sync( SyncFlags.FromHost )] int CurrentPhaseValue { get; set; }
	Phase CurrentPhase
	{
		get => (Phase)CurrentPhaseValue;
		set => CurrentPhaseValue = (int)value;
	}
	TimeUntil _nextPhase;

	internal static bool IsPlaying( MapState map ) =>
		map?.GetComponent<RoundState>() is not { CurrentPhase: not Phase.Playing };

	internal bool EndRound( int delay )
	{
		if ( CurrentPhase != Phase.Playing ) return false;
		CurrentPhase = Phase.Ending;
		_nextPhase = delay;
		foreach ( var timer in GetComponent<MapState>().Entities.OfType<RoundTimer>() )
			if ( timer.IsValid() ) timer.StopTimer();
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || CurrentPhase == Phase.Playing || _nextPhase > 0 ) return;

		var map = GetComponent<MapState>();
		if ( CurrentPhase == Phase.Ending )
		{
			CurrentPhase = Phase.Starting;
			_nextPhase = StartDelay;
			foreach ( var entity in map.Entities )
			{
				if ( !entity.IsValid() ) continue;
				switch ( entity )
				{
					case ControlPoint point: point.ResetRound(); break;
					case ControlPointMaster master: master.ResetRound(); break;
					case CaptureArea area: area.ResetRound(); break;
					case ObjectiveItem item: item.ResetRound(); break;
					case LocalState state: state.ResetRound(); break;
					case ScoreEvent score: score.ResetRound(); break;
					case RoundTimer timer: timer.ResetRound(); break;
					case ToggleBrush toggle: toggle.ResetRound(); break;
					case SpriteEffect { Temporary: false } sprite: sprite.Initialize(); break;
					case BreakableBrush brush:
						brush.GetComponent<DemolitionTarget>( true )?.ResetRound();
						brush.ResetRound();
						break;
				}
			}
			GetComponent<TeamSpawns>()?.ResetRoundPlayers();
		}
		else
		{
			CurrentPhase = Phase.Playing;
			foreach ( var timer in map.Entities.OfType<RoundTimer>() )
				if ( timer.IsValid() ) timer.StartRound();
		}
	}
}

using System;

namespace Descent;

// One value snapshot per pending standalone transition. No scene, player or asset references.
internal readonly record struct MineCarry( int Destination, int Score, int Lives, float Energy, float Shields,
	int Owned, int Laser, bool Quad, int Vulcan, int Primary, int Secondary, int Concussion, int Homing, int Proximity, int Smart, int Mega )
{
	internal uint RandomState { get; init; } = 1;
	internal Dictionary<Guid, MineCarry> Guests { get; init; }
	internal int Slot { get; init; }
	internal int Kills { get; init; }
	internal int Deaths { get; init; }
	internal int[] Matrix { get; init; }
	internal bool Arena { get; init; }
	internal ReadOnlyMemory<(int Frame, int Left)> Phases { get; init; }
}

public partial class GameMount
{
	internal MineCarry? PendingPilot;
	internal Texture ScorePage( MineResult result, string name, int hostages, int prior, bool notice )
	{
		using var file = OpenHog();
		var pixels = MineScorePage.Compose( _hog, file, Palette, result, name, hostages, prior, notice );
		return Texture.Create( 320, 200 ).WithName( "Descent score" ).WithData( pixels ).Finish();
	}
}

public sealed partial class PyroGX
{
	internal MineCarry Carry( MineResult result, int prior )
	{
		var state = new MineCarry( result.NextLevel, prior + result.Total, result.Lives, Energy, Shields,
			_owned, LaserLevel, Quad, Vulcan, Primary, Secondary, _ammo[0], _ammo[1], _ammo[2], _ammo[3], _ammo[4] );
		if ( result.Died ) state = new MineCarry( state.Destination, state.Score, state.Lives, 100, 100, 1, 0, false, 0, 0, 0, 0, 0, 0, 0, 0 );
		return state with { Slot = PlayerSlot, Kills = Kills, Deaths = Deaths };
	}

	internal void RestorePilot( MineCarry state )
	{
		PreviousPoints = state.Score;
		Kills = state.Kills;
		Deaths = state.Deaths;
		Energy = Math.Max( 100, state.Energy );
		Shields = Math.Max( 100, state.Shields );
		_owned = state.Owned;
		LaserLevel = state.Laser;
		Quad = state.Quad;
		Vulcan = state.Vulcan;
		Primary = state.Primary;
		Secondary = state.Secondary;
		_ammo[0] = Math.Max( 7 - Difficulty, state.Concussion );
		_ammo[1] = state.Homing;
		_ammo[2] = state.Proximity;
		_ammo[3] = state.Smart;
		_ammo[4] = state.Mega;
		Missiles = _ammo[Secondary];
	}
}

public sealed partial class DescentLevel
{
	int _priorScore, _initialLives = 3;
	Texture _page;
	MineEnding _ending;
	Sandbox.UI.Panel _soloHud;
	float? _oldOpacity;

	// HudLayer belongs to the game assembly. Keep the mount independent
	// and affect only that local panel during the solo full-screen sequence.
	void HideSoloHud()
	{
		if ( !Standalone || Scene != Game.ActiveScene || _soloHud.IsValid() ) return;
		foreach ( var layer in Scene.GetAllComponents<PanelComponent>() )
		{
			if ( layer.GetType().Name != "HudLayer" || !layer.Panel.IsValid() ) continue;
			_soloHud = layer.Panel;
			_oldOpacity = _soloHud.Style.Opacity;
			_soloHud.Style.Opacity = 0;
			break;
		}
	}

	bool _notice, _changing, _advance;
	double _deadline;
	public int CampaignScore => _priorScore + MapScore + (Result?.Bonus.Total ?? 0);

	MineCarry CampaignState( MineResult result ) => _levelShip.Carry( result, _priorScore ) with
	{
		RandomState = _random.State,
		Phases = _materials.SavePhases()
	};

	MineCarry? ConsumePilot( ref MineCarry? pending )
	{
		var incoming = pending;
		pending = null;
		if ( incoming is not { } state || state.Arena != TotalChaos || state.Destination != LevelNumber ) return null;
		_pendingMatrix = state.Matrix;
		_priorScore = state.Score;
		_guestCarry = state.Guests;
		_initialLives = state.Lives;
		_random.State = state.RandomState;
		_materials.RestorePhases( state.Phases.Span );
		return state;
	}

	void FinishLevel( MineResult result )
	{
		LeaveExterior();
		ClearWalk();
		if ( !TotalChaos && Standalone && !Application.IsHeadless && Networking.IsHost && Connection.All.Count <= 1 && _levelShip.IsValid() && !result.GameOver )
		{
			_levelShip.BeginEscape( this );
			HideSoloHud();
			if ( result.CampaignComplete )
			{
				if ( Music ) _root.GetComponent<DescentMusic>()?.Play( 3, false );
				try { _ending = GameMount.Current.ReadEnding(); }
				catch ( Exception e ) when ( e is InvalidDataException or IOException ) { Log.Warning( $"Descent ending unavailable. {e.Message}" ); }
			}
			if ( _ending == null ) ShowScore( result, result.Secret );
		}
		LevelCompleted?.Invoke( result );
	}

	void ShowScore( MineResult result, bool notice )
	{
		_page?.Dispose();
		_page = GameMount.Current.ScorePage( result, Mine.Name, HostagesTotal, _priorScore, notice );
		_notice = notice;
		_deadline = Time.NowDouble + 300;
	}

	internal void RequestScoreAdvance()
	{
		if ( _page != null || _ending != null ) _advance = true;
	}

	void UpdateScore( MineResult result )
	{
		if ( _changing || Scene != Game.ActiveScene ) return;
		// E also exits the seat in flight. Only accept a new physical press on this page.
		bool pressed = _advance || Input.Keyboard.Pressed( "E" ) || Input.Keyboard.Pressed( "Enter" ) || Input.Keyboard.Pressed( "Escape" );
		_advance = false;
		if ( _ending != null )
		{
			try
			{
				if ( !_ending.Tick( Time.NowDouble, pressed || Input.Keyboard.Pressed( "Space" ), Input.Keyboard.Pressed( "Escape" ) ) ) return;
			}
			catch ( Exception e ) when ( e is InvalidDataException or IOException )
			{
				Log.Warning( $"Descent ending unavailable. {e.Message}" );
			}
			_ending.Dispose();
			_ending = null;
			ShowScore( result, false );
			return;
		}
		if ( !pressed && (_notice || Time.NowDouble <= _deadline) ) return;
		if ( _notice ) { ShowScore( result, false ); return; }
		// The final solo page starts a new campaign only on confirmation.
		// Never transfer the old pilot, pickups, lives or score to Level 1.
		if ( result.CampaignComplete )
		{
			if ( !pressed ) return;
			_changing = true;
			if ( !SwitchMine( 1, null ) ) _changing = false;
			return;
		}
		if ( result.NextLevel == 0 ) return;
		_changing = true;
		if ( !SwitchMine( result.NextLevel, CampaignState( result ) ) ) _changing = false;
	}

	protected override void OnPreRender()
	{
		if ( _page == null && _ending == null )
		{
			if ( Mine != null ) DrawGeneratorLights();
			if ( _escape is { Walking: true, Phase: not EscapePhase.Finished } && _escapingShip.IsValid() )
				DrawWalker( _escapingShip );
			if ( _viewShip != null && (!_viewShip.IsValid() || _viewShip.FinishState != 5) )
			{
				LeaveExterior();
				ClearWalk();
			}
			if ( _outsideActor.IsValid() ) _outsideActor.GetComponent<PyroGX>()?.WriteLight( new Vector3( 1, 1, 2 ) );
			return;
		}
		if ( !Scene.Camera.IsValid() ) return;
		using var p = Scene.Camera.BeginHud();
		p.Texture( _ending?.Screen ?? _page, p.Bounds, _ending?.Tint ?? Color.White, Sandbox.Rendering.FilterMode.Point );
	}

	void ClearScore()
	{
		if ( _soloHud.IsValid() && _soloHud.Style.Opacity == 0 ) _soloHud.Style.Opacity = _oldOpacity;
		_soloHud = null;
		_oldOpacity = null;
		_ending?.Dispose();
		_ending = null;
		_page?.Dispose();
		_page = null;
		_changing = _notice = _advance = false;
		_initialLives = 3;
		_priorScore = 0;
		_guestCarry = null;
		_pendingMatrix = null;
		_stars?.Dispose();
		_stars = null;
		_rows = null;
		_roundEnding = _secretRoute = false;
	}
}

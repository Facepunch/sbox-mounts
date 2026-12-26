using System;

namespace Descent;

public sealed partial class PyroGX
{
	// GAMESEQ.C and NETWORK.C track completion per pilot. Each ship owns
	// its flight and equipment until all remaining participants finish.
	[Sync( SyncFlags.FromHost )] internal int FinishState { get; private set; }
	[Sync( SyncFlags.FromHost )] internal int PlayerSlot { get; set; }
	[Sync( SyncFlags.FromHost )] internal int PlayerPoints { get; set; }
	[Sync( SyncFlags.FromHost )] internal int PlayerRescues { get; set; }
	[Sync( SyncFlags.FromHost )] internal int PreviousPoints { get; set; }
	[Sync( SyncFlags.FromHost )] internal int Kills { get; set; }
	[Sync( SyncFlags.FromHost )] internal int Deaths { get; set; }
	[Sync( SyncFlags.FromHost )] internal Vector3 ExitEye { get; private set; }
	[Sync( SyncFlags.FromHost )] internal Rotation ExitRotation { get; private set; }
	// Send one atomic snapshot. The network serializer drops the readonly
	// record properties, including the nested bonus, on remote clients.
	[Sync( SyncFlags.FromHost )] internal string ResultSnapshot { get; private set; }
	internal MineResult PlayerResult { get; private set; }
	internal MineEscape ExitRun;
	internal bool Ready;
	double _exitDeadline;
	Texture _pilotPage;

	internal void StartExit( MineResult result, MineEscape run )
	{
		if ( FinishState != 0 ) return;
		PlayerResult = result;
		if ( !SimulationOwner.TotalChaos ) ResultSnapshot = Json.Serialize( result );
		ExitRun = run;
		BeginEscape( SimulationOwner );
		if ( GetComponent<SphereCollider>() is { } hull ) hull.Enabled = false;
		if ( run != null ) { FinishState = 5; UpdateExitView(); }
		else ShowResult();
	}

	void ShowResult()
	{
		FinishState = PlayerResult.Died ? 3 : PlayerResult.Secret ? 4 : 2;
		_exitDeadline = Time.NowDouble + (SimulationOwner.TotalChaos ? 60 : 300);
		ExitRun = null;
	}

	internal void StepExit()
	{
		if ( FinishState == 5 )
		{
			ExitRun.Tick( SimulationOwner.Mine );
			UpdateExitView();
			if ( ExitRun.Phase == EscapePhase.Finished ) ShowResult();
		}
		else if ( FinishState != 0 && Time.NowDouble > _exitDeadline ) Ready = true;
	}

	void UpdateExitView()
	{
		var level = SimulationOwner;
		Transform Pose( RetailMine.Point p, RetailMine.Attitude a ) =>
			new( level.WorldTransform.PointToWorld( p.Position ), level.WorldRotation * Rotation.LookAt( a.Forward.Direction, a.Up.Direction ) );
		if ( !ExitRun.Walking ) FlyEscape( Pose( ExitRun.Pilot.Position, ExitRun.Pilot.Orientation ) );
		else level.WalkerPose( this, ExitRun );
		if ( ExitRun.Phase is EscapePhase.Outside or EscapePhase.Stopped )
		{
			int portal = 1 + (ExitRun.Path.Last * 6 + ExitRun.Path.ExitSide) + (ExitRun.Path.Length << 16);
			OutsidePortal = (ExitRun.Pilot.Position - ExitRun.Portal).Dot( ExitRun.Exit.Forward ) > 0 ? -portal : portal;
		}
		var eye = Pose( ExitRun.Eye, ExitRun.View );
		ExitEye = eye.Position;
		ExitRotation = eye.Rotation;
	}

	[Rpc.Host]
	void AcceptResult()
	{
		if ( FinishState is not (2 or 3 or 4) ) return;
		var pilot = ExitWalker.IsValid() ? ExitWalker : GetOccupant();
		if ( !pilot.IsValid() || (pilot.Network.Owner != Rpc.Caller && !(Rpc.Caller == Connection.Local && !pilot.IsProxy)) ) return;
		Ready = true;
	}

	void DrawResult( CameraComponent camera )
	{
		var map = SimulationOwner;
		if ( !map.IsValid() || map.Mine == null ) return;
		if ( map.TotalChaos ) { map.DrawKillMatrix( camera ); return; }
		if ( PlayerResult.Level == 0 )
		{
			if ( string.IsNullOrEmpty( ResultSnapshot ) ) return;
			PlayerResult = Json.Deserialize<MineResult>( ResultSnapshot );
		}
		_pilotPage ??= GameMount.Current.ScorePage( PlayerResult, map.Mine.Name, map.HostagesTotal, PreviousPoints, false );
		using var p = camera.BeginHud();
		p.Texture( _pilotPage, p.Bounds, Color.White, Sandbox.Rendering.FilterMode.Point );
	}
}

public sealed partial class DescentLevel
{
	bool _roundEnding, _secretRoute;
	internal bool RoundMode => Standalone && (_roundEnding || GeneratorMultiplayer);
	Dictionary<Guid, MineCarry> _guestCarry;

	internal PyroGX PlayerShip( GameObject attacker )
	{
		if ( !attacker.IsValid() ) return null;
		var direct = attacker.GetComponentInParent<PyroGX>();
		if ( direct.IsValid() && direct.SimulationOwner == this ) return direct;
		var player = attacker.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() ) return null;
		if ( _levelShip.IsValid() && _levelShip.GetOccupant() == player ) return _levelShip;
		if ( _guests != null ) foreach ( var guest in _guests )
			if ( guest.IsValid() && guest.GetOccupant() == player ) return guest;
		return null;
	}

	void Award( int points, PyroGX ship )
	{
		if ( TotalChaos ) return;
		MapScore += points;
		if ( ship.IsValid() ) ship.PlayerPoints += points;
	}

	internal void RecordKill( PyroGX victim, GameObject attacker )
	{
		if ( !RoundMode && !TotalChaos ) return;
		victim.Deaths++;
		var killer = PlayerShip( attacker );
		if ( !killer.IsValid() )
		{
			if ( attacker.IsValid() && attacker.GetComponentInParent<DescentReactor>().IsValid() ) victim.Kills--;
			return;
		}
		killer.Kills += killer == victim ? -1 : 1;
		if ( killer != victim && !TotalChaos && killer.PreviousPoints + killer.PlayerPoints >= 1000 ) Award( -1000, killer );
		if ( !_network.IsValid() ) return;
		int key = 8 * killer.PlayerSlot + victim.PlayerSlot;
		_network.KillMatrix.TryGetValue( key, out int n );
		_network.KillMatrix[key] = n + 1;
	}

	void PlayerExit( PyroGX ship, bool secret, bool died, MineEscape run = null )
	{
		if ( !ship.IsValid() || ship.FinishState != 0 ) return;
		_roundEnding = true;
		_secretRoute |= secret;
		var result = TotalChaos ? TotalChaosMission.Result( LevelNumber, died, 3, 0 ) :
			MineResult.Resolve( LevelNumber, secret, died, Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 ),
				ship.PlayerPoints, ship.PreviousPoints, ship.Shields, ship.Energy, ship.PlayerRescues, HostagesTotal, 3, true );
		ship.StartExit( result, run );
	}

	// NETWORK.C network_endlevel_poll. A secret exit wins even if a normal
	// exit was used first. A disconnected slot cannot block the remaining pilots.
	void PollRound()
	{
		if ( !_roundEnding || _changing || !Networking.IsHost || !_levelShip.IsValid() ) return;
		bool escaped = true, ready = true;
		void Check( PyroGX ship )
		{
			if ( !ship.IsValid() ) return;
			if ( ship.FinishState == 0 ) escaped = false;
			if ( !ship.Ready ) ready = false;
		}
		Check( _levelShip );
		if ( _guests != null ) foreach ( var guest in _guests ) Check( guest );
		if ( !escaped ) return;
		if ( Result == null )
		{
			int next = TotalChaos ? _levelShip.PlayerResult.NextLevel : MineResult.Destination( LevelNumber, _secretRoute );
			Result = _levelShip.PlayerResult with { NextLevel = next, Secret = _secretRoute };
		}
		if ( !ready || Result is not { } result ) return;
		_changing = true;
		LevelCompleted?.Invoke( result );
		if ( result.NextLevel == 0 || Scene != Game.ActiveScene || Mine == null ) return;
		var carry = RoundState( result );
		if ( !SwitchMine( result.NextLevel, carry, TotalChaos ) ) _changing = false;
	}

	// NETWORK.C network_update_netgame sends the entire 8x8 match table.
	// Only multi_new_game clears it. Do not retain the old network object.
	MineCarry RoundState( MineResult result )
	{
		var matrix = new int[64];
		if ( _network.IsValid() ) foreach ( var pair in _network.KillMatrix ) matrix[pair.Key] = pair.Value;
		var guests = new Dictionary<Guid, MineCarry>();
		if ( _guests != null ) foreach ( var guest in _guests )
			if ( guest.IsValid() && guest.AssignedPilot != null )
				guests[guest.AssignedPilot.Id] = guest.Carry( guest.PlayerResult with { NextLevel = result.NextLevel }, guest.PreviousPoints );
		return CampaignState( result ) with { Guests = guests, Matrix = matrix, Arena = TotalChaos };
	}
}

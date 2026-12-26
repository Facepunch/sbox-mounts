namespace Descent;

// Mounted scene roots use Snapshot mode. Put changing portal state on one
// host-owned object, independent of the lifetime of any particular robot.
[Hide]
public sealed class MineNetwork : Component
{
	[Sync( SyncFlags.FromHost )] public DescentLevel Level { get; internal set; }
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, int> Portals { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, int> Monitors { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, int> KillMatrix { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public int Score { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Rescued { get; internal set; }
	[Sync( SyncFlags.FromHost )] public ulong GeneratorLights { get; internal set; }
	[Sync( SyncFlags.FromHost )] public NetDictionary<int, int> MorphLights { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public int Duration { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Shake { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Elapsed { get; internal set; }

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost && Level.IsValid() ) Level.ReceiveNetwork( this );
	}
}

public sealed partial class DescentLevel
{
	MineNetwork _network;
	int[] _pendingMatrix;

	void CreateNetwork()
	{
		var go = new GameObject( false, "Mine portal state" ) { NetworkMode = NetworkMode.Object };
		_actors.Add( go );
		_network = go.AddComponent<MineNetwork>();
		_network.Level = this;
		if ( _pendingMatrix != null )
		{
			for ( int i = 0; i < _pendingMatrix.Length; i++ )
				if ( _pendingMatrix[i] != 0 ) _network.KillMatrix[i] = _pendingMatrix[i];
			_pendingMatrix = null;
		}
		_network.GeneratorLights = _lightMask;
		_network.Score = MapScore;
		_network.Rescued = HostagesOnBoard;
		// NETWORK.C network_create_monitor_vector includes damage from before joining.
		foreach ( var face in _moving )
			if ( face.Monitor >= 0 && face.Side.Overlay != Mine.GetSide( face.Monitor / 6, face.Monitor % 6 ).Overlay )
				_network.Monitors[face.Monitor] = face.Side.Overlay;
		if ( !go.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, AlwaysTransmit = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
			throw new System.InvalidOperationException( "Failed to publish mine state" );
	}

	// The level already updates these faces after each batch of simulation ticks.
	// Replicate only changed flags, frame and phase. No per-robot wall copies.
	void SyncPortal( int index, RetailMine.Wall wall )
	{
		if ( !_network.IsValid() ) return;
		ref var state = ref Walls.States[index];
		int initial = wall.Flags | (wall.State << 8);
		bool present = _network.Portals.TryGetValue( index, out int packed );
		if ( Networking.IsHost )
		{
			int current = state.Flags | (state.Phase << 8) | ((state.Frame + 1) << 16);
			if ( current == initial )
			{
				if ( present ) _network.Portals.Remove( index );
			}
			else if ( !present || current != packed ) _network.Portals[index] = current;
			return;
		}
		if ( !present ) packed = initial;
		state.Flags = packed & 255;
		state.Phase = (packed >> 8) & 255;
		state.Frame = (packed >> 16) - 1;
	}

	internal void ReceiveNetwork( MineNetwork source )
	{
		if ( Mine == null || Networking.IsHost ) return;
		_network = source;
		MapScore = source.Score;
		HostagesOnBoard = source.Rescued;
		_lightMask = source.GeneratorLights;
		if ( source.Duration <= 0 ) return;
		if ( !ReactorDestroyed )
		{
			_materials.Critical = true;
			_duration = source.Duration;
			_elapsed = System.Math.Max( 0, source.Elapsed - MineClock.Frame );
			_flashAngle = System.Math.Min( _elapsed, _duration * 65536 + 11 * 4096 - MineClock.Frame ) & 65535;
			SecondsLeft = _duration - (_elapsed >> 16);
			if ( _core.IsValid() ) _core.ShowDestroyed();
		}
		if ( source.Elapsed < 0 )
		{
			if ( _elapsed >= 0 )
			{
				_elapsed = -1;
				SecondsLeft = -4; // FUELCEN.C ends on the first white value above 64.
				_materials.Flash( MineLighting.Flash( _flashAngle ), 63 );
				MineExploded?.Invoke();
			}
			return;
		}
		if ( source.Elapsed > _elapsed && _elapsed >= 0 )
		{
			_rock = PyroGX.Rock( _elapsed == 0 ? 0 : SecondsLeft, (short)source.Shake, source.Shake >> 16 );
			Countdown( source.Elapsed - _elapsed, source.Elapsed - _elapsed );
		}
	}
}

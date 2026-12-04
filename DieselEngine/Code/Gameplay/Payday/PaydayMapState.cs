namespace Diesel;

/// <summary>
/// Live state relay for snapshot-networked map objects, keyed by placed <c>GameObject.Id</c>.
/// The host spawns this <c>NetworkMode.Object</c> child to sync sequences, disabled units and interactions.
/// Clients rebuild runtime models locally, including on late join.
/// </summary>
[Hide]
[Alias( "Diesel.PaydayMissionSync" )]
public sealed class PaydayMapState : Component
{
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, string> UnitSequences { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public NetList<Guid> DisabledUnits { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, string> DoorStates { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, string> AlarmStates { get; set; } = new();
	[Sync( SyncFlags.FromHost )] public NetDictionary<Guid, string> CameraStates { get; set; } = new();

	// Cache instances as well as IDs to restore reloaded objects silently.
	readonly Dictionary<Guid, (PaydayUnitState Target, string State)> appliedLocally = [];
	readonly Dictionary<Guid, GameObject> disabledLocally = [];
	readonly HashSet<Guid> silentUnits = [];
	readonly HashSet<Guid> silentDoors = [];
	readonly Dictionary<Guid, (PaydayDoor Target, string State)> doorsApplied = [];
	readonly Dictionary<Guid, (PaydayAlarm Target, string State)> alarmsApplied = [];
	readonly Dictionary<Guid, (PaydaySecurityCamera Target, string State)> camerasApplied = [];
	bool primed;

	/// <summary>The sync object for a scene containing a PAYDAY map.</summary>
	internal static PaydayMapState For( Scene scene )
	{
		if ( scene is null ) return null;
		// Cache the relay to avoid per-frame scene scans.
		if ( cached.IsValid() && cached.Scene == scene ) return cached;
		return cached = scene.GetAllComponents<PaydayMapState>().FirstOrDefault();
	}
	static PaydayMapState cached;

	/// <summary>Snapshot map objects cannot receive RPCs. Their presses use this live object instead.</summary>
	[Rpc.Host]
	public void RequestDoor( Guid id, GameObject source )
	{
		if ( !Networking.IsHost ) return;
		Scene.Directory.FindByGuid( id )?.Components.Get<PaydayDoor>( FindMode.EverythingInSelf )?.ToggleHost( source );
	}

	[Rpc.Host]
	public void RequestAlarm( Guid id, GameObject source )
	{
		if ( !Networking.IsHost ) return;
		Scene.Directory.FindByGuid( id )?.Components.Get<PaydayAlarm>( FindMode.EverythingInSelf )?.DisableHost( source );
	}

	/// <summary>Host: record a unit's full applied-sequence list.</summary>
	internal void SetUnitState( GameObject unit, IReadOnlyList<string> sequences )
	{
		if ( !Networking.IsHost || !unit.IsValid() ) return;
		string state = string.Join( "|", sequences );
		UnitSequences[unit.Id] = state;
	}

	/// <summary>Host: a unit was disabled.</summary>
	internal void SetDisabled( GameObject unit )
	{
		if ( !Networking.IsHost || !unit.IsValid() || DisabledUnits.Contains( unit.Id ) ) return;
		DisabledUnits.Add( unit.Id );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost )
		{
			// MapInstance only auto-spawns top-level Object roots, not this nested child.
			// Also handle a lobby started after the map was loaded.
			if ( Networking.IsActive && !Network.Active )
				GameObject.NetworkSpawn();
			return;
		}
		if ( GetComponentInParent<MapInstance>() is { IsLoaded: false } ) return;
		ApplyReplicatedState();
	}

	// Kept separate from the authority check for disposable-scene reconstruction tests.
	internal void ApplyReplicatedState()
	{
		if ( !primed )
		{
			silentUnits.UnionWith( UnitSequences.Keys );
			silentDoors.UnionWith( DoorStates.Keys );
			primed = true;
		}
		// Restore the join snapshot silently; skip unchanged, still-valid targets.
		foreach ( var (id, state) in UnitSequences )
		{
			bool applied = appliedLocally.TryGetValue( id, out var current );
			if ( applied && current.Target.IsValid() && current.State == state ) continue;
			if ( Scene.Directory.FindByGuid( id ) is not { } go || go.Components.Get<PaydayUnitState>( FindMode.EverythingInSelf ) is not { } marker ) continue;
			if ( applied && ReferenceEquals( current.Target, marker ) && current.State == state ) continue;
			bool silent = silentUnits.Remove( id ) || (applied && !ReferenceEquals( current.Target, marker ));
			marker.ApplyState( state.Split( '|', StringSplitOptions.RemoveEmptyEntries ), audible: !silent );
			appliedLocally[id] = (marker, state);
		}
		foreach ( var (id, state) in DoorStates )
		{
			bool applied = doorsApplied.TryGetValue( id, out var current );
			if ( applied && current.Target.IsValid() && current.State == state ) continue;
			if ( Scene.Directory.FindByGuid( id )?.Components.Get<PaydayDoor>( FindMode.EverythingInSelf ) is not { } door ) continue;
			if ( applied && ReferenceEquals( current.Target, door ) && current.State == state ) continue;
			bool silent = silentDoors.Remove( id ) || (applied && !ReferenceEquals( current.Target, door ));
			door.ApplyState( Json.Deserialize<PaydayDoor.NetworkState>( state ), !silent );
			doorsApplied[id] = (door, state);
		}
		foreach ( var (id, state) in AlarmStates )
		{
			bool applied = alarmsApplied.TryGetValue( id, out var current );
			if ( applied && current.Target.IsValid() && current.State == state ) continue;
			if ( Scene.Directory.FindByGuid( id )?.Components.Get<PaydayAlarm>( FindMode.EverythingInSelf ) is not { } alarm ) continue;
			if ( applied && ReferenceEquals( current.Target, alarm ) && current.State == state ) continue;
			alarm.ApplyState( Json.Deserialize<PaydayAlarm.NetworkState>( state ) );
			alarmsApplied[id] = (alarm, state);
		}
		foreach ( var (id, state) in CameraStates )
		{
			bool applied = camerasApplied.TryGetValue( id, out var current );
			if ( applied && current.Target.IsValid() && current.State == state ) continue;
			if ( Scene.Directory.FindByGuid( id )?.Components.Get<PaydaySecurityCamera>( FindMode.EverythingInSelf ) is not { } camera ) continue;
			if ( applied && ReferenceEquals( current.Target, camera ) && current.State == state ) continue;
			camera.ApplyState( Json.Deserialize<PaydaySecurityCamera.NetworkState>( state ) );
			camerasApplied[id] = (camera, state);
		}
		foreach ( var id in DisabledUnits )
			if ( !(disabledLocally.TryGetValue( id, out var done ) && done.IsValid()) && Scene.Directory.FindByGuid( id ) is { } go
				&& (!disabledLocally.TryGetValue( id, out var current ) || !ReferenceEquals( current, go )) )
			{
				go.Enabled = false;
				disabledLocally[id] = go;
			}
	}
}

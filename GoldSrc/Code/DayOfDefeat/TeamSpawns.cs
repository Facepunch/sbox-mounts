using System;
using GoldSrc.Maps;

namespace GoldSrc.DayOfDefeat;

/// <summary>
/// Assigns a side from the map's spawn points when the host game hasn't assigned one.
/// </summary>
[Hide]
public sealed class TeamSpawns : Component
{
	[Property] public List<SpawnPoint> Allies { get; set; } = [];
	[Property] public List<SpawnPoint> Axis { get; set; } = [];

	const float SpawnMatchDistance = 96f;

	readonly Dictionary<Guid, ObjectiveTeam> _teams = [];
	readonly HashSet<DayOfDefeatPlayer> _assigned = [];
	TimeUntil _nextCheck;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _nextCheck > 0 ) return;
		_nextCheck = 0.1f;
		_assigned.RemoveWhere( participant => !participant.IsValid() );

		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( !player.Active || MapState.PlayerVitals( player ) is not { Health: > 0 } ) continue;

			var owner = player.Network.Owner?.Id ?? Guid.Empty;
			if ( player.GetComponent<DayOfDefeatPlayer>( true ) is { IsValid: true } existing )
			{
				if ( owner == Guid.Empty ) continue;
				if ( existing.Team == ObjectiveTeam.Neutral ) _teams.Remove( owner );
				else _teams[owner] = existing.Team;
				continue;
			}

			var position = player.WorldPosition;
			var alliesDistance = NearestStartDistance( Allies, position );
			var axisDistance = NearestStartDistance( Axis, position );
			if ( MathF.Min( alliesDistance, axisDistance ) > SpawnMatchDistance ) continue;

			var nearbyTeam = alliesDistance <= axisDistance ? ObjectiveTeam.Allies : ObjectiveTeam.Axis;
			var team = owner != Guid.Empty && _teams.TryGetValue( owner, out var previousTeam ) ? previousTeam : nearbyTeam;
			if ( team != nearbyTeam && !TryMoveToTeamStart( player, team ) ) continue;

			AssignPlayer( player, team );
		}
	}

	void AssignPlayer( PlayerController player, ObjectiveTeam team )
	{
		var participant = player.GameObject.AddComponent<DayOfDefeatPlayer>();
		participant.Team = team;
		_assigned.Add( participant );
		if ( player.Network.Owner is { } owner ) _teams[owner.Id] = team;
		player.GameObject.Network.Refresh( participant );
	}

	static float NearestStartDistance( List<SpawnPoint> starts, Vector3 position )
	{
		var distance = float.PositiveInfinity;
		foreach ( var start in starts )
		{
			if ( start is { IsValid: true, Active: true } )
				distance = MathF.Min( distance, position.Distance( start.WorldPosition ) );
		}
		return distance;
	}

	internal void ResetRoundPlayers()
	{
		var reserved = new List<BBox>();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Active || MapState.PlayerVitals( player ) is not { Health: > 0 } vitals ) continue;
			if ( player.GetComponent<DayOfDefeatPlayer>() is not { IsValid: true, Team: ObjectiveTeam.Allies or ObjectiveTeam.Axis } participant ) continue;

			TryMoveToTeamStart( player, participant.Team, reserved );
			vitals.Health = vitals.MaxHealth;
			vitals.Armour = 0;
		}

		RespawnDeadPlayers( reserved );
	}

	void RespawnDeadPlayers( List<BBox> reserved )
	{
		if ( _teams.Count == 0 ) return;

		// The map can run in other games. Resolve the stock Sandbox respawn API only when it is present in this scene.
		var type = Game.TypeLibrary.GetType( "GameManager", exactFullName: true );
		var respawn = type?.GetMethod( "Respawn" );
		if ( respawn is not { IsPublic: true, IsStatic: false, Parameters: [var connectionParameter] } ||
			connectionParameter.ParameterType != typeof( Connection ) || !typeof( Component ).IsAssignableFrom( respawn.ReturnType ) ) return;

		GameObjectSystem manager = null;
		Scene.RunEvent<ISceneStartup>( listener =>
		{
			if ( listener is GameObjectSystem system && system.GetType() == type.TargetType )
				manager = system;
		} );
		if ( manager is null ) return;

		var living = Scene.GetAllComponents( respawn.ReturnType )
			.Where( pawn => pawn is Component.IDamageable { Health: > 0 } )
			.Select( pawn => pawn.Network.Owner ).ToHashSet();
		foreach ( var connection in Connection.All.ToArray() )
		{
			if ( living.Contains( connection ) || !_teams.TryGetValue( connection.Id, out var team ) ) continue;
			var pawn = respawn.InvokeWithReturn<Component>( manager, [connection] );
			if ( pawn is not { IsValid: true } || pawn.GetComponent<PlayerController>( true ) is not { IsValid: true } player ) continue;
			if ( !player.GetComponent<DayOfDefeatPlayer>( true ).IsValid() )
				AssignPlayer( player, team );
			if ( player.GetComponent<DayOfDefeatPlayer>() is { Team: ObjectiveTeam.Allies or ObjectiveTeam.Axis } participant )
				TryMoveToTeamStart( player, participant.Team, reserved );
		}
	}

	bool TryMoveToTeamStart( PlayerController player, ObjectiveTeam team, List<BBox> reserved = null )
	{
		var starts = team == ObjectiveTeam.Allies ? Allies : Axis;
		var scale = MathF.Abs( player.WorldTransform.UniformScale );
		var hull = player.BodyBox( scale, player.BodyHeight / player.CurrentHeight );
		foreach ( var start in starts )
		{
			if ( start is not { IsValid: true, Active: true } ) continue;
			var position = start.WorldPosition;
			var floor = Scene.Trace.Box( hull, position + Vector3.Up * 4, position + Vector3.Down * 96 )
				.WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
			if ( floor.StartedSolid || floor.GameObject?.GetComponentInParent<PlayerController>().IsValid() == true ) continue;
			if ( floor.Hit ) position = floor.EndPosition;

			var feet = position + Vector3.Up;
			var bounds = hull + feet;
			if ( reserved?.Any( occupied => occupied.Overlaps( bounds ) ) == true ) continue;
			var clearance = Scene.Trace.Box( hull, feet, feet )
				.WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
			if ( clearance.Hit || clearance.StartedSolid ) continue;

			var destination = new Transform( position, start.WorldRotation );
			if ( player.IsProxy )
				MovementTrigger.TeleportFromHost( player, destination );
			else
				MovementTrigger.Teleport( player.GameObject, destination );
			reserved?.Add( bounds );
			return true;
		}

		return false;
	}

	protected override void OnDisabled()
	{
		foreach ( var participant in _assigned )
		{
			if ( !participant.IsValid() ) continue;
			if ( participant.CarriedObjective.IsValid() ) participant.CarriedObjective.Drop( participant );
			var player = participant.GameObject;
			participant.Destroy();
			if ( player.IsValid() ) player.Network.Refresh();
		}
		_assigned.Clear();
		_teams.Clear();
	}
}

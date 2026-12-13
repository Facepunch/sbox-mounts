namespace Quake;

public enum MatchMode { Campaign, Deathmatch, CaptureTheFlag, OneFlag, Cooperative }

internal static class MatchModes
{
	internal static bool IsDeathmatch( this MatchMode mode ) =>
		mode is MatchMode.Deathmatch or MatchMode.CaptureTheFlag or MatchMode.OneFlag;
}

[Hide]
public sealed class FlagMatch : Component
{
	public enum Team { Red, Blue, Neutral }

	public readonly record struct Start( GameObject Point, Team Team );
	[Property] public List<Start> Starts { get; set; } = [];
	[Property] public List<TeamFlag> TeamFlags { get; set; } = [];
	[Property] public LevelTransition Score { get; set; }
	[Sync( SyncFlags.FromHost )] public int RedCaptures { get; private set; }
	[Sync( SyncFlags.FromHost )] public int BlueCaptures { get; private set; }

	private readonly Dictionary<System.Guid, Team> teams = [];

	internal Team TeamFor( Connection player )
	{
		if ( teams.TryGetValue( player.Id, out var team ) ) return team;
		int balance = 0;
		foreach ( var member in Connection.All )
			if ( teams.TryGetValue( member.Id, out var assigned ) ) balance += assigned == Team.Red ? 1 : -1;
		return teams[player.Id] = balance > 0 ? Team.Blue : Team.Red;
	}

	internal void SpawnPlayer( PlayerController player )
	{
		if ( player.Network.Owner is not { } owner ) return;
		var team = TeamFor( owner );
		var choices = Starts.Where( start => start.Team == team && start.Point.IsValid() ).ToArray();
		if ( choices.Length > 0 )
		{
			var point = Game.Random.FromArray( choices ).Point;
			Teleporter.RelocatePlayer( player, point.WorldPosition, point.WorldRotation, Vector3.Zero );
		}
		MapSecrets.ShowMessage( $"You are on the {team} team", owner );
	}

	internal void Capture( Team scoringTeam, Team requiredFlag, PlayerController player, string sound, Vector3 position )
	{
		var carried = TeamFlags.FirstOrDefault( flag => flag.IsValid() && flag.Team == requiredFlag && flag.Carrier == player );
		if ( !carried.IsValid() || player.Network.Owner is not { } owner ) return;
		if ( scoringTeam == Team.Red ) RedCaptures++; else BlueCaptures++;
		foreach ( var member in Connection.All )
			if ( member == owner ) Score.Award( member, 15 );
			else if ( teams.TryGetValue( member.Id, out var team ) && team == scoringTeam ) Score.Award( member, 10 );
		carried.ReturnHome();
		MapAudio.Play( sound, position );
		MapSecrets.ShowMessage( $"{owner.DisplayName} captured the {carried.Team} flag!\nRed {RedCaptures}   Blue {BlueCaptures}", null );
	}
}

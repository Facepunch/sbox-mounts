namespace IWEngine.CallOfDuty2;

/// <summary>Moves a player like the game does.</summary>
[Hide]
public sealed class SoldierMove : PlayerMove
{
	internal override IWMount Game => IWMount.Of( GameMount.Id );
	private protected override bool IsWanted => SoldierSystem.IsMoving;
	private protected override bool IsFrozen => Match.IsFrozen;
	private protected override bool HasBothKeys => Match.HasKeys;
	private protected override bool TakeCrouch() => Match.Current.TakeCrouch();
	private protected override void Share( int stance ) => SoldierSystem.Share( Controller, stance );
	private protected override void ShareVault( int up, int over, float upTime, float overTime ) => SoldierSystem.ShareVault( Controller, up, over, upTime, overTime );
	private protected override bool Vaults => true;
	private protected override void HearVault() => Game?.Speaker?.PlayAt( "gear_rattle_run", Controller.WorldPosition + Vector3.Up * 40 );

	/// <summary>What moves a player, or null when that isn't up to the game.</summary>
	internal static SoldierMove Of( PlayerController player ) => player.IsValid() && player.GetComponent<SoldierMove>() is { IsUsed: true } move ? move : null;

	private protected override void HearLanding( bool hard )
	{
		Game?.Speaker?.PlayOn( "land", Ground, Controller.WorldPosition );
		if ( hard ) Game?.Speaker?.PlayAt( "land_damage", Controller.WorldPosition );
	}

	private protected override void HearStep( Pose how, float speed )
	{
		if ( Game?.Speaker is not { } sounds ) return;
		sounds.PlayOn( how switch { Pose.Crawl => "step_prone", Pose.Walk => "step_walk", _ => "step_run" }, Ground, Controller.WorldPosition );
		if ( how != Pose.Crawl ) sounds.PlayAt( how == Pose.Walk ? "gear_rattle_walk" : "gear_rattle_run", Controller.WorldPosition + Vector3.Up * 40 );
	}
}

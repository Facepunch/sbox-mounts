namespace IWEngine.CallOfDuty;

/// <summary>Moves a player like the game does.</summary>
[Hide]
public sealed partial class SoldierMove : PlayerMove
{
	internal const float SprintScale = 1.5f;
	const float SprintStep = 80;

	internal override IWMount Game => IWMount.Of( GameMount.Id );
	private protected override bool IsWanted => SoldierSystem.IsMoving;
	private protected override bool IsFrozen => Match.IsFrozen;
	private protected override bool HasBothKeys => Match.HasKeys;
	private protected override bool TakeCrouch() => Match.Current.TakeCrouch();
	private protected override void Share( int stance ) => SoldierSystem.Share( Controller, stance );
	private protected override void ShareVault( int up, int over, float upTime, float overTime ) => SoldierSystem.ShareVault( Controller, up, over, upTime, overTime );
	private protected override bool Vaults => SoldierSystem.Vaults;
	/// <summary>The soldiers of the campaign take their time for it, which is too slow for a match.</summary>
	private protected override float VaultScale => 0.8f;
	private protected override void HearVault() => Game?.Speaker?.PlayAt( "gear_rattle_run", Controller.WorldPosition + Vector3.Up * 40 );
	private protected override int WantedLean => IsSprinting ? 0 : Match.LeanWanted;
	private protected override void ShareLean( int side ) => SoldierSystem.ShareLean( Controller, side );
	Held Held => Weapon as Held;
	SoundPlayer Sounds => Game?.Speaker;

	/// <summary>What moves a player, or null when that isn't up to the game.</summary>
	internal static SoldierMove Of( PlayerController player ) => player.IsValid() && player.GetComponent<SoldierMove>() is { IsUsed: true } move ? move : null;

	/// <summary>Nobody walks while they shoot with one of the heavy guns.</summary>
	bool IsPlanted => Held is Gun { IsAiming: true, Kind.Weapon.IsHeavy: true } && OnGround;

	private protected override void ReadKeys( Vector3 input )
	{
		if ( !IsFrozen && !IsPlanted ) TendSprint( input, Held );
	}

	private protected override float Adjust( float speed ) => IsPlanted || Match.LeansInPlace ? 0 : IsSprinting ? speed * SprintScale : speed;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		// Only their own computer knows for sure
		if ( IsProxy && Controller.IsValid() ) IsSprinting = Expansion.IsOn && Stance == Stance.Standing && Controller.IsOnGround && Controller.Velocity.WithZ( 0 ).Length > Speed * (Held?.Kind?.Weapon.MoveScale ?? 1) * 1.2f;
	}

	private protected override float StepLength => IsSprinting ? SprintStep : RunStep;

	private protected override void HearLanding( bool hard )
	{
		Sounds?.PlayOn( "land", Ground, Controller.WorldPosition );
		if ( hard ) Sounds?.PlayAt( "land_damage", Controller.WorldPosition );
	}

	private protected override void HearStep( Pose how, float speed )
	{
		if ( Sounds is not { } sounds ) return;
		var way = how == Pose.Walk ? "walk" : IsSprinting ? "sprint" : "run";
		sounds.PlayOn( how == Pose.Crawl ? "step_prone" : $"step_{way}", Ground, Controller.WorldPosition );
		if ( how != Pose.Crawl ) sounds.PlayAt( $"gear_rattle_{way}", Controller.WorldPosition + Vector3.Up * 40 );
	}
}

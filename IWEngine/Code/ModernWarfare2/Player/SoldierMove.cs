namespace IWEngine.ModernWarfare2;

/// <summary>Moves a player like the game does, which also lets them sprint.</summary>
[Hide]
public sealed partial class SoldierMove : PlayerMove
{
	internal const float SprintScale = 1.5f;
	/// <summary>Whoever is faster than this can only be sprinting.</summary>
	internal const float SprintsFrom = Speed * 1.2f;
	/// <summary>How long anyone can sprint, how fast the breath comes back, and how much of it they need to go on.</summary>
	const float SprintTime = 4, BreathBack = 0.6f, LeastBreath = 1;

	internal override IWMount Game => IWMount.Of( GameMount.Id );
	private protected override bool IsWanted => SoldierSystem.IsMoving;
	private protected override bool IsFrozen => Match.IsFrozen;
	private protected override bool HasBothKeys => Match.HasKeys;
	private protected override bool TakeCrouch() => Match.Current.TakeCrouch();
	private protected override void Share( int stance ) => SoldierSystem.Share( Controller, stance );
	private protected override void ShareVault( int up, int over, float upTime, float overTime ) => SoldierSystem.ShareVault( Controller, up, over, upTime, overTime );
	private protected override bool Vaults => true;
	private protected override bool VaultsFast => Match.Has( Controller, Perks.FastMantle );
	private protected override void HearVault() => Game?.Speaker?.PlayAt( IsProxy ? "gear_rattle_mantle" : "gear_rattle_plr_mantle", Controller.WorldPosition + Vector3.Up * 40 );

	/// <summary>What moves a player, or null when that isn't up to the game.</summary>
	internal static SoldierMove Of( PlayerController player ) => player.IsValid() && player.GetComponent<SoldierMove>() is { IsUsed: true } move ? move : null;

	/// <summary>Whether the player runs as fast as possible, with the gun down.</summary>
	internal bool IsSprinting { get; private set; }
	float _breath = SprintTime;
	float MostBreath => SprintTime * (Match.Has( Controller, Perks.Marathon ) ? 1000 : 1);
	private protected override bool IsDown => Match.IsDown( Controller );

	private protected override void ReadKeys( Vector3 input ) => IsSprinting = !Match.IsFrozen && Sprints( input, Weapon as Held );

	private protected override float Adjust( float speed )
	{
		if ( IsSprinting ) speed *= SprintScale;
		if ( Match.Has( Controller, Perks.Lightweight ) ) speed *= Perks.SpeedMore;
		speed *= Dazes.Speed;
		if ( Controller.IsOnGround ) AirSpeedCap = MathF.Max( Speed, speed );
		return speed;
	}

	bool Sprints( Vector3 input, Held held )
	{
		bool wants = Input.Down( "run" ) && input.x > 0.5f && Stance == Stance.Standing && !Input.Down( "attack1" ) && held is not ({ IsAimed: true } or { IsReloading: true } or { IsKnifing: true } or Throwable { IsBusy: true });
		wants &= _breath > (IsSprinting ? 0 : LeastBreath);
		_breath = Math.Clamp( _breath + Time.Delta * (wants ? -1 : BreathBack), 0, MostBreath );
		return wants;
	}

	private protected override void HearLanding( bool hard )
	{
		Game?.Speaker?.PlayOn( IsProxy ? "land" : "land_plr", Ground, Controller.WorldPosition );
		if ( hard ) Game?.Speaker?.PlayAt( IsProxy ? "land_damage" : "land_plr_damage", Controller.WorldPosition );
	}

	private protected override void HearStep( Pose how, float speed )
	{
		if ( Game?.Speaker is not { } sounds ) return;
		var (step, own) = (how switch { Pose.Crawl => "prone", Pose.Walk => "walk", _ => speed > SprintsFrom ? "sprint" : "run" }, IsProxy ? "" : "_plr");
		float loud = Match.Has( Controller, Perks.DeadSilence ) ? Perks.QuietSteps : IsProxy ? Match.Loudness( Match.IdOf( Controller ) ) : 1;
		sounds.PlayOn( $"step_{step}{own}", Ground, Controller.WorldPosition, loud );
		if ( how != Pose.Crawl ) sounds.PlayAt( $"gear_rattle{own}_{step}", Controller.WorldPosition + Vector3.Up * 40, loud );
	}
}

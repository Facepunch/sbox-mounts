namespace Doom;

public sealed class WolfensteinSoldier : Soldier
{
	[Sync( SyncFlags.FromHost )] private TimeSince? burst { get; set; }
	private int shots;
	internal override void StartAttack( MonsterRifle rifle )
	{
		if ( burst is { } elapsed && elapsed < 34f / 35 ) return;
		burst = 0;
		shots = 0;
	}

	protected override void OnPain() => burst = null;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || Health <= 0 || burst is not { } elapsed || Weapon is not MonsterRifle rifle ) return;
		if ( shots == 0 && elapsed >= 20f / 35 ) { rifle.Fire(); shots++; }
		if ( shots == 1 && elapsed >= 30f / 35 ) { rifle.Fire(); shots++; }
		if ( elapsed >= 35f / 35 ) burst = null;
	}

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 7;
		if ( burst is { } elapsed && elapsed < 35f / 35 )
			return (int)(elapsed * 35) switch { < 10 => 4, < 20 => 5, < 24 => 6, < 30 => 5, < 34 => 6, _ => 5 };
		return moving ? tic / 6 % 4 : tic / 10 % 2;
	}
}

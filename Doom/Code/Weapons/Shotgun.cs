namespace Doom;

public sealed class Shotgun : Weapon
{
	[Property] public bool DoubleBarrel { get; set; }
	[Property] public SoundEvent OpenSound { get; set; }
	[Property] public SoundEvent LoadSound { get; set; }
	[Property] public SoundEvent CloseSound { get; set; }

	private TimeSince? attack;
	private int previousTic;
	private int ShellCost => DoubleBarrel ? 2 : 1;
	public override bool HasPrimaryAmmo() => !IsHeld || PrimaryAmmoType is not null && Ammo1 >= ShellCost;
	public override bool ShouldAvoid => !HasPrimaryAmmo();

	public override void PrimaryAttack()
	{
		if ( DoubleBarrel && attack.HasValue && previousTic < 51 && attack.Value >= 51f / 35 )
			PlayMechanism( CloseSound );
		attack = 0;
		previousTic = -1;
	}

	protected override void OnHolstered()
	{
		attack = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( attack is not { } elapsed || IsProxy || !IsHeld ) return;
		int tic = (int)(elapsed * 35);
		if ( tic == previousTic ) return;
		if ( previousTic < 3 && tic >= 3 )
		{
			if ( !TakePrimaryAmmo( ShellCost ) ) { attack = null; return; }
			FireHitscan( DoubleBarrel ? 360f / 8192 : 360f / 16384, DoubleBarrel );
		}
		if ( DoubleBarrel )
		{
			if ( previousTic < 24 && tic >= 24 ) PlayMechanism( OpenSound );
			if ( previousTic < 38 && tic >= 38 ) PlayMechanism( LoadSound );
			if ( previousTic < 51 && tic >= 51 ) PlayMechanism( CloseSound );
		}
		previousTic = tic;
		if ( tic >= (DoubleBarrel ? 62 : 44) ) attack = null;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	private void PlayMechanism( SoundEvent sound )
	{
		PlayWeaponSound( sound );
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != (DoubleBarrel ? 10 : 6) ) return;
		int tic = attack is { } elapsed ? (int)(elapsed * 35) : -1;
		if ( DoubleBarrel )
		{
			int index = tic switch { < 10 => 0, < 45 => 1 + (tic - 10) / 7, < 51 => 6, < 57 => 7, _ => 0 };
			DrawFrame( painter, center, index );
			if ( tic is >= 3 and < 12 ) DrawFrame( painter, center, tic < 8 ? 8 : 9 );
			return;
		}
		int frame = tic switch
		{
			< 10 => 0,
			< 15 => 1,
			< 20 => 2,
			< 24 => 3,
			< 29 => 2,
			< 34 => 1,
			_ => 0
		};
		DrawFrame( painter, center, frame );
		if ( tic is >= 3 and < 10 ) DrawFrame( painter, center, tic < 7 ? 4 : 5 );
	}
}

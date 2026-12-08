namespace Doom.LegacyOfRust;

public sealed class CalamityBlade : Weapon
{
	private const float StageTime = 20f / 35;
	[Property] public string WavePath { get; set; }
	[Property] public SoundEvent ReleaseSound { get; set; }
	[Sync( SyncFlags.FromHost )] private int Charge { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil NextStage { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil Recovery { get; set; }
	private bool held;
	private bool sentPress;

	public override bool HasPrimaryAmmo() => Charge > 0 || !IsHeld || Ammo1 >= 10;
	public override bool ShouldAvoid => !HasPrimaryAmmo();
	public override void PrimaryAttack()
	{
		if ( sentPress ) return;
		sentPress = true;
		SetHeld( true );
	}

	protected override void Think()
	{
		if ( !sentPress || Input.Down( "attack1" ) ) return;
		sentPress = false;
		SetHeld( false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void SetHeld( bool down )
	{
		held = down && IsActive;
		if ( held && Charge == 0 && Recovery <= 0 ) AddStage();
	}

	private bool AddStage()
	{
		if ( WavePath is null || !TakePrimaryAmmo( 10 ) ) return false;
		Charge++;
		NextStage = StageTime;
		if ( FireSound is not null ) MapAudio.Play( FireSound, WorldPosition, Owner );
		return true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost ) return;
		if ( !IsActive || !Attacker.IsValid() ) { held = false; Charge = 0; return; }
		if ( Charge == 0 )
		{
			if ( held && Recovery <= 0 && Ammo1 >= 10 ) AddStage();
			return;
		}
		if ( NextStage > 0 || (held && Charge < 5 && AddStage()) ) return;
		int count = 3 * Charge;
		var ray = AimRay;
		var forward = Rotation.FromYaw( ray.Forward.EulerAngles.yaw ).Forward;
		for ( int i = 0; i < count; i++ )
		{
			float angle = (i - (count - 1) * 0.5f) * 5;
			Projectile.Launch( WavePath, Attacker, new Ray( ray.Position, Rotation.FromYaw( angle ) * forward ) );
		}
		if ( ReleaseSound is not null ) MapAudio.Play( ReleaseSound, WorldPosition, Owner );
		AlertMonsters();
		Charge = 0;
		Recovery = StageTime;
	}

	protected override void OnHolstered()
	{
		sentPress = false;
		if ( Networking.IsHost ) { held = false; Charge = 0; }
		base.OnHolstered();
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != 26 ) return;
		if ( Recovery > 0 )
		{
			int tic = 20 - (int)System.Math.Ceiling( Recovery.Relative * 35 );
			DrawFrame( painter, center, tic < 3 ? 4 : tic < 8 ? 5 : tic < 12 ? 3 : tic < 16 ? 2 : 1 );
			return;
		}
		DrawFrame( painter, center, 0 );
		if ( Charge > 0 )
		{
			int tic = 20 - (int)System.Math.Ceiling( NextStage.Relative * 35 );
			DrawFrame( painter, center, 6 + (Charge - 1) * 4 + (tic < 6 ? 0 : tic < 11 ? 1 : tic < 16 ? 2 : 3) );
		}
	}
}

namespace Doom;

public sealed class Chainsaw : PairedAttackWeapon
{
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent IdleSound { get; set; }
	[Property] public SoundEvent ContactSound { get; set; }
	private SoundHandle motor;
	private TimeUntil idleAt;

	protected override bool Strike()
	{
		var aim = AimRay;
		float yaw = (Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 )) * (360f / 16384);
		var hit = BulletTrace( new Ray( aim.Position, Rotation.FromYaw( yaw ) * aim.Forward ), Ballistics.Range, 0 ).Run();
		bool contact = hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is not null;
		if ( contact ) ShootBullet( hit, Game.Random.Int( 1, 10 ) * 2, 0, hitboxTags: false );
		PlayCut( contact );
		return contact;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	private void PlayCut( bool contact )
	{
		AlertMonsters();
		idleAt = 4f / 35;
		PlayMotor( contact ? ContactSound : FireSound );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		PlayMotor( StartSound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Application.IsHeadless && IsActive && idleAt <= 0 && motor?.IsPlaying != true ) PlayMotor( IdleSound );
	}

	private void PlayMotor( SoundEvent sound )
	{
		if ( Application.IsHeadless || sound is null ) return;
		motor?.Stop();
		motor = PlayWeaponSound( sound );
	}

	protected override void OnDisabled()
	{
		motor?.Stop();
		motor = null;
		base.OnDisabled();
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != 4 ) return;
		int tic = CycleTic;
		DrawFrame( painter, center, tic is >= 0 and < 8 ? tic / 4 : 2 + (int)(Time.Now * 35 / 4) % 2 );
	}
}

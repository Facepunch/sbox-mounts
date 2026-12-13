namespace Quake;

public abstract class MeleeWeapon : ImpactWeapon
{
	[Property] public string WallSound { get; set; }
	protected virtual float ImpactTime => 0.2f;
	protected virtual float Reach => 64;
	protected virtual float Damage => 20;
	protected virtual void Miss( Ray aim ) { }
	protected TimeUntil NextSwing { get; set; }
	private bool swinging;

	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		ShootEffects();
		StartSwing();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void StartSwing()
	{
		if ( !IsActive || NextSwing > 0 ) return;
		NextSwing = PrimaryDelay;
		swinging = true;
	}

	protected override void OnHolstered()
	{
		swinging = false;
		base.OnHolstered();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !swinging || NextSwing > PrimaryDelay - ImpactTime ) return;
		swinging = false;
		if ( !IsActive || !Attacker.IsValid() ) return;
		var aim = Holder is PlayerController player
			? new Ray( player.WorldPosition + Vector3.Up * 40, player.EyeAngles.Forward )
			: AimRay;
		var hit = BulletTrace( aim, Reach, 0 ).Run();
		if ( !hit.Hit )
		{
			Miss( aim );
			return;
		}
		bool wall = hit.GameObject?.GetComponentInParent<IDamageable>() is null;
		ShowImpact( hit.HitPosition - aim.Forward * 4, !wall );
		if ( wall && WallSound is not null ) MapAudio.Play( WallSound, Attacker.WorldPosition );
		ShootBullet( hit, Damage, 0, Attacker, GameObject, ["melee"], hitboxTags: false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowImpact( Vector3 position, bool blood ) =>
		EmitImpact( position, Vector3.Zero, blood, blood ? 40 : 20 );
}

public sealed class Axe : MeleeWeapon { }

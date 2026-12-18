namespace Source1.Bgt;

public sealed class Melee : MeleeWeapon, Component.IDamageable.IEvents
{
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	[Property] public float ContactDelay { get; set; }
	[Property] public float ChargedContactDelay { get; set; }
	[Property] public int StunChance { get; set; }

	[Property] public string ChargeIntro { get; set; }
	[Property] public string ChargeLoop { get; set; }
	[Property] public string ChargeRelease { get; set; }
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => ChargeIntro is null ? []
		: [(ChargeIntro, false), (ChargeLoop, true), (ChargeRelease, false)];

	TimeUntil? _contact;
	TimeSince? _held;
	bool _charging, _loop;
	internal override bool ShouldPlayIdle => !_charging && base.ShouldPlayIdle;
	bool _powerAttack;
	const string PowerAttackTag = "bgt_power_attack";
	SoundHandle _windup;

	public override void PrimaryAttack()
	{
		if ( ChargeIntro is null || !HasOwner ) Swing();
		else _held ??= (TimeSince)0;
	}

	void Swing()
	{
		_contact = _charging ? ChargedContactDelay : ContactDelay;
		_powerAttack = _charging;
		var aim = AimRay;
		if ( _charging ) ChargeEffect( ChargeRelease, true );
		else MeleeSwingEffects( aim.Position, aim.Project( Range ), alternate: false, playSound: true );
		SetNextFire( _charging && Setup.ViewModel.IsValid() ? WeaponClips.Duration( Setup.ViewModel, ChargeRelease ) : PrimaryDelay );
		_held = null;
		_charging = _loop = false;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ChargeEffect( string clip, bool swing = false )
	{
		if ( WeaponModel is SourceViewModel view ) view.PlaySequence( clip );
		else if ( swing ) WeaponModel?.OnAttack();
		if ( !swing )
		{
			if ( clip == ChargeIntro && !Application.IsDedicatedServer && Sounds.WeaponSound( this, "special1" ) is { } sound )
				_windup = Sounds.PlayWeaponSound( this, sound );
			return;
		}
		_windup?.Stop();
		Sounds.PlayWeaponSound( this, "special2" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		base.Think();
		if ( _held is { } held )
		{
			var duration = _charging && Setup.ViewModel.IsValid() ? WeaponClips.Duration( Setup.ViewModel, ChargeIntro ) : 0;
			if ( !Input.Down( "attack1" ) && (!_charging || held >= 0.25f + System.MathF.Max( PrimaryDelay, duration )) )
				Swing();
			else if ( !_charging && held >= 0.25f )
			{
				_charging = true;
				ChargeEffect( ChargeIntro );
			}
			else if ( _charging && !_loop && Input.Down( "attack1" ) && held >= 0.25f + duration )
			{
				_loop = true;
				ChargeEffect( ChargeLoop );
			}
		}
		if ( _contact is not { } delay || delay > 0 ) return;
		_contact = null;
		var hit = TraceSwing( AimRay );
		if ( !hit.Hit ) return;
		var damage = _powerAttack ? Damage * 2 : Damage;
		MeleeHit( hit, damage, damage * DamageForce.ImpulsePerDamage, ContactSound( hit.GameObject ),
			_powerAttack ? [DamageTags.Melee, PowerAttackTag] : null );
	}

	internal static string ContactSound( GameObject target ) => Npcs.IsCharacter( target ) ? "melee_hit" : "melee_hit_world";

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || StunChance <= 0 || hit.AcceptedDamage <= 0 || hit.DamageInfo.Weapon != GameObject ) return;
		if ( Npcs.HealthOf( hit.Victim ) is not { Health: > 0 } ) return;
		var chance = hit.DamageInfo.Hitbox?.Tags.Contains( "head" ) == true ? StunChance * 1.5f : StunChance;
		if ( hit.DamageInfo.Tags.Contains( PowerAttackTag ) || System.Random.Shared.Next( 101 ) <= chance )
			Stun.Apply( hit.Victim );
	}

	protected override void OnHolstered()
	{
		_windup?.Stop();
		_contact = null;
		_held = null;
		_charging = _loop = false;
		base.OnHolstered();
	}
}

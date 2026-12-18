namespace Source1.Bgt;

public sealed class Syringe : MeleeWeapon, Component.IDamageable.IEvents
{
	[Property] public float ContactDelay { get; set; }
	[Property] public string Miss { get; set; }
	[Property] public string Discard { get; set; }
	[Property] public int EmptyBodyGroup { get; set; }
	[Sync( SyncFlags.FromHost )] bool Spent { get; set; }

	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => [(Miss, false), (Discard, false)];
	TimeUntil? _contact;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );
	public override bool CanPrimaryAttack() => !Spent && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		if ( Spent || _contact.HasValue ) return;
		var hit = TraceSwing( AimRay );
		bool inject = hit.GameObject.IsValid() && (hit.GameObject.GetComponentInParent<PlayerController>().IsValid()
			|| hit.GameObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid());
		Stab( inject );
		_contact = ContactDelay;
		SetNextFire( PrimaryDelay );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Stab( bool inject )
	{
		if ( !inject && WeaponModel is SourceViewModel view ) view.PlaySequence( Miss );
		else WeaponModel?.OnAttack();
		Sounds.PlayWeaponSound( this, "melee_miss" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		base.Think();
		if ( _contact is not { } delay || delay > 0 ) return;
		_contact = null;
		var hit = TraceSwing( AimRay );
		if ( !hit.Hit ) return;
		MeleeHit( hit, Damage, 0, Melee.ContactSound( hit.GameObject ) );
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || Spent || hit.AcceptedDamage <= 0 || hit.DamageInfo.Weapon != GameObject ) return;
		if ( !hit.Victim.GetComponent<PlayerController>().IsValid() && !hit.Victim.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid() ) return;
		Spent = true;
		hit.Victim.GetOrAddComponent<SyringePoison>().Inject( hit.Instigator, GameObject );
		_ = DiscardAfterStab();
	}

	async Task DiscardAfterStab()
	{
		await GameTask.DelaySeconds( PrimaryDelay );
		if ( !this.IsValid() ) return;
		ShowDiscard();
		await GameTask.DelaySeconds( Setup.ViewModel.IsValid() ? WeaponClips.Duration( Setup.ViewModel, Discard ) : 0 );
		if ( !this.IsValid() ) return;
		if ( Inventory.IsValid() ) Inventory.Remove( this );
		else GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowDiscard()
	{
		if ( WeaponModel is not SourceViewModel view ) return;
		view.Renderer.SetBodyGroup( "weapons", EmptyBodyGroup );
		view.PlaySequence( Discard );
	}

	protected override void OnHolstered()
	{
		_contact = null;
		base.OnHolstered();
	}
}

[Hide]
public sealed class SyringePoison : Component, Component.IDamageable.IEvents
{
	GameObject _attacker, _weapon;
	TimeUntil _expires, _nextTick;

	internal void Inject( GameObject attacker, GameObject weapon )
	{
		_attacker = attacker;
		_weapon = weapon;
		_expires = 60;
		_nextTick = 1.5f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _expires < 0 ) { Destroy(); return; }
		if ( _nextTick > 0 ) return;
		_nextTick = 1.5f;
		var hit = new DamageInfo( 30, _attacker.IsValid() ? _attacker : null, _weapon.IsValid() ? _weapon : null ) { Position = WorldPosition };
		hit.Tags.Add( "poison" );
		GetComponent<IDamageable>()?.OnDamage( hit );
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && death.Victim == GameObject ) Destroy();
	}
}

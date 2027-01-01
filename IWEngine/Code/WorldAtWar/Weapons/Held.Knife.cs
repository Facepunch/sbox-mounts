using Sandbox.Npcs;

namespace IWEngine.WorldAtWar;

// The knife, which everyone who holds something from the game also has
public abstract partial class Held
{
	/// <summary>Sandbox uses the game's own key for something else.</summary>
	const string KnifeKey = "H";
	const float KnifeReach = 70, KnifeLunge = 110, KnifeWidth = 8, LungeSpeed = 330, KnifeSlack = 80;
	/// <summary>The game's own times: until a cut or a stab lands, and until the next one can begin.</summary>
	const float SlashDelay = 0.05f, StabDelay = 0.15f, SlashTime = 0.5f, StabTime = 1;
	const float CutPush = 4000;

	KnifeView _knife;
	TimeSince _sinceSwing;
	float _landsAt;
	bool _struck;

	/// <summary>The owner's hands are busy with a knife.</summary>
	internal bool IsKnifing => _knife.IsValid();
	/// <summary>The best knife that the holder has.</summary>
	GunKind Blade => Mount?.GetGun( Owner.IsValid() && Owner.GetComponent<BaseInventoryComponent>()?.Items.OfType<Knife>().Any( x => x.GunName == GunKind.BowieId ) == true ? GunKind.BowieId : GunKind.KnifeId );

	private protected virtual bool CanSwing => !IsKnifing;

	private protected void ReadKnifeKey()
	{
		if ( Input.Keyboard.Pressed( KnifeKey ) && CanSwing ) Swing( Blade );
	}

	/// <summary>Use the best knife, whichever key that is.</summary>
	internal void QuickKnife()
	{
		if ( CanSwing ) Swing( Blade );
	}

	/// <summary>Use a knife. Someone who is close gets stabbed, others may get cut.</summary>
	private protected void Swing( GunKind blade )
	{
		if ( !IsLocal || IsKnifing || blade is null ) return;
		var eye = Owner.EyeTransform;
		var near = BulletTrace( new Ray( eye.Position, eye.Forward ), KnifeLunge, KnifeWidth ).Run();
		bool stabs = near.Hit && near.GameObject.IsValid() && near.GameObject.GetComponentInParent<BaseNpc>().IsValid();
		_knife = KnifeView.Show( this, blade, stabs ? GunAction.Stab : GunAction.Slash );
		if ( !IsKnifing ) return;

		if ( IsReloading ) CancelReload();
		SetNextPrimaryFire( stabs ? StabTime : SlashTime );
		_sinceSwing = 0;
		_landsAt = stabs ? StabDelay : SlashDelay;
		_struck = false;
		if ( stabs && near.Distance > KnifeReach / 2 && Owner.IsOnGround ) Owner.Body.Velocity = eye.Forward.WithZ( 0 ).Normal * LungeSpeed;
		// Only the Bowie knife's animation has one
		if ( !stabs && blade.Gear == Gear.Knife ) Sounds?.PlayFlat( Sounds.FirstOf( "melee_swing_small_plr", "melee_swing_plr" ) );
		ShowSwing();
	}

	void TendKnife()
	{
		if ( !IsKnifing ) return;
		if ( !_struck && _sinceSwing >= _landsAt )
		{
			_struck = true;
			var eye = Owner.EyeTransform;
			var hit = BulletTrace( new Ray( eye.Position, eye.Forward ), KnifeReach, KnifeWidth ).Run();
			if ( hit.Hit && hit.GameObject.IsValid() ) Cut( hit.GameObject, hit.HitPosition, hit.Normal );
		}
		if ( !_knife.IsOver ) return;
		PutKnifeAway();
		View?.Return();
	}

	void PutKnifeAway()
	{
		if ( _knife.IsValid() ) _knife.GameObject.Destroy();
		_knife = null;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Cut( GameObject target, Vector3 at, Vector3 normal )
	{
		if ( !target.IsValid() || !Owner.IsValid() || at.Distance( Owner.EyeTransform.Position ) > KnifeReach + KnifeSlack || Blade is not { } blade ) return;
		ShowCut( target, at, normal, GunHit.IsFlesh( target, null ) );
		var from = Owner.EyeTransform.Position;
		var damage = new DamageInfo { Damage = blade.Weapon.MeleeDamage, Attacker = Owner.GameObject, Weapon = GameObject, Position = at, Origin = from, Impulse = (at - from).Normal * CutPush };
		damage.Tags.Add( "slash" );
		target.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	private protected bool _swung;

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowSwing()
	{
		_swung = true;
		if ( Owner.IsValid() ) Owner.GetComponent<SurvivorBody>()?.Slash();
		if ( !IsLocal && Owner.IsValid() ) Sounds?.Play( Sounds.FirstOf( "melee_swing_small", "melee_swing" ), Owner.GameObject, Vector3.Up * 50 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowCut( GameObject target, Vector3 at, Vector3 normal, bool flesh )
	{
		if ( Sounds is not { } sounds ) return;
		sounds.PlayAt( flesh ? "melee_knife_hit_body" : "melee_knife_hit_other", at );
		if ( flesh ) GunHit.Bleed( sounds, target, at, -normal, true, false );
	}
}

namespace Source1.Css;

/// <summary>
/// The primary attack slashes. The shorter secondary stab deals triple damage behind a player or bot.
/// </summary>
[Title( "CS:S Knife" )]
[Category( "Counter-Strike: Source" )]
[Alias( "Source1.CssKnife", "CssKnife" )]
public sealed class Knife : MeleeWeapon
{
	static readonly BBox SwingHull = new( new Vector3( -16, -16, -18 ), new Vector3( 16, 16, 18 ) );

	[Property] public bool DamageCharacters { get; set; } = true;
	[Property] public float SwingForce { get; set; } = 1000f;

	const float SlashDamage = 15;
	const float StabDamage = 65;
	const float SlashRange = 48;
	internal const float StabRange = 32;
	const float SlashHitDelay = 0.5f;
	const float SlashMissDelay = 0.4f;
	const float StabHitDelay = 1.1f;
	const float StabMissDelay = 1;

	internal override bool ShouldPlayIdle => true;

	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0 && NextPrimaryFire <= 0;

	TimeUntil _fullSlash;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_fullSlash = DeployTime + 0.4f;
		if ( !Application.IsDedicatedServer ) PlaySound( "Weapon_Knife.Deploy" );
	}

	// The holder aims the swing from eye height. The knife model has no muzzle attachment.
	public override Transform GetMuzzleTransform() => Holder is Sandbox.Npcs.BaseNpc npc
		? new( npc.EyePosition, npc.WorldRotation ) : base.GetMuzzleTransform();

	public override void PrimaryAttack()
	{
		if ( Holder is Bot { ActiveSchedule: Sandbox.Npcs.Schedules.CombatEngageSchedule engage } bot && engage.Target.IsValid() )
		{
			var target = engage.Target;
			var forward = target.GetComponentInChildren<PlayerController>()?.EyeTransform.Rotation.Forward ?? target.WorldRotation.Forward;
			if ( forward.Dot( target.WorldPosition - bot.WorldPosition ) >= 0 || Game.Random.Float( 0, 100 ) < 33.3f )
			{
				SecondaryAttack();
				return;
			}
		}
		Swing( false );
	}

	public override void SecondaryAttack() => Swing( true );

	void Swing( bool stab )
	{
		var aim = AimRay;
		var trace = Scene.Trace.Ray( aim, stab ? StabRange : SlashRange )
			.IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger" );
		var tr = trace.Run();
		if ( !tr.Hit ) tr = trace.Size( SwingHull ).Run();
		var delay = stab ? (tr.Hit ? StabHitDelay : StabMissDelay) : (tr.Hit ? SlashHitDelay : SlashMissDelay);
		var damage = stab ? StabDamage : _fullSlash < 0 ? 20 : SlashDamage;
		if ( stab && tr.GameObject.IsValid() )
		{
			var player = tr.GameObject.GetComponentInParent<PlayerController>();
			var victim = player?.GameObject ?? tr.GameObject.GetComponentInParent<Bot>()?.GameObject;
			if ( victim.IsValid() )
			{
				var forward = player.IsValid() ? player.EyeTransform.Rotation.Forward : victim.WorldRotation.Forward;
				var towards = (victim.WorldPosition - AimIgnoreRoot.WorldPosition).WithZ( 0 ).Normal;
				if ( towards.Dot( forward.WithZ( 0 ).Normal ) > 0.8f ) damage *= 3;
			}
		}
		_fullSlash = delay + 0.4f;
		SetNextPrimaryFire( delay );
		SetNextSecondaryFire( stab ? delay : SlashHitDelay );
		SwingEffects( new ShotEffect( tr.HitPosition, tr.Hit, tr.Normal, tr.GameObject, tr.Surface, aim.Position ), stab );
		if ( !DamageCharacters && Npcs.IsCharacter( tr.GameObject ) ) return;
		tr.Direction = aim.Forward;
		ShootBullet( tr, damage, SwingForce, hitboxTags: false );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SwingEffects( ShotEffect shot, bool stab )
	{
		if ( stab && WeaponModel is SourceViewModel view && Setup.ViewModel.IsValid() )
		{
			var sequences = ModelSequences.Of( Setup.ViewModel );
			var clip = sequences.FindActivity( shot.Hit ? "ACT_VM_HITCENTER2" : "ACT_VM_MISSCENTER2" )
				?? sequences.Get( shot.Hit ? "stab" : "stab_miss" )?.Name;
			if ( clip is not null ) view.PlayMeleeSwing( clip );
			else view.OnAttack( shot.Hit ? shot.HitPosition : null, shot.Origin );
		}
		else WeaponModel?.OnAttack( shot.Hit ? shot.HitPosition : null, shot.Origin );
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( shot.Origin is { } start ) WaterImpact.TrySplash( Scene, start, shot.HitPosition );
		if ( shot.Hit ) _ = PlayImpact( shot, stab );
		else PlaySound( "Weapon_Knife.Slash" );
	}

	async Task PlayImpact( ShotEffect shot, bool stab )
	{
		await GameTask.DelaySeconds( stab ? 0.2f : 0.1f );
		if ( !IsValid || !shot.HitObject.IsValid() ) return;
		var player = shot.HitObject.GetComponentInParent<PlayerController>();
		PlaySound( player.IsValid() ? stab ? "Weapon_Knife.Stab" : "Weapon_Knife.Hit" : "Weapon_Knife.HitWall" );
		ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ) );
	}

	void PlaySound( string name )
	{
		if ( Sounds.Sound( name, MountContent.OfWeapon( this ) ) is { } sound ) GameObject.PlaySound( sound );
	}
}

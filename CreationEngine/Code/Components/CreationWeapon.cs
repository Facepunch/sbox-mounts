using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace CreationEngine;

/// <summary>
/// The sound of a weapon hitting a surface.
/// </summary>
public sealed class ImpactSound
{
	/// <summary>The surface's name.</summary>
	public string Surface { get; set; }
	public SoundEvent Sound { get; set; }
}

/// <summary>
/// A weapon that's swung, by players and actors alike. The first attack swings it one way and then the other, and the
/// second is slower and hurts more.
/// </summary>
[Title( "Creation Engine Weapon" )]
[Category( "Creation Engine" )]
public sealed class CreationWeapon : BaseCombatWeapon
{
	/// <summary>How far to the sides of where it's aimed it still hits.</summary>
	const float SwingRadius = 10;

	const float ImpulsePerDamage = 250;

	/// <summary>What NPCs of other games take its range to be until they can reach whoever they're after, and then.</summary>
	const float ApproachRange = 10, StrikeRange = 1000;

	/// <summary>How much of its reach they leave, as whoever they're after could move away.</summary>
	const float StrikeReach = 0.9f;
	const float RangeInterval = 0.1f, ApproachInterval = 0.5f;

	/// <summary>How fast its attacks are.</summary>
	[Property, Group( "Creation Engine" )] public float Speed { get; set; } = 1;

	[Property, Group( "Creation Engine" )] public List<MeleeAttack> Attacks { get; set; } = [];
	[Property, Group( "Creation Engine" )] public MeleeAttack PowerAttack { get; set; }
	[Property, Group( "Creation Engine" )] public bool CanDrop { get; set; } = true;

	/// <summary>The model that lies in the world, and that's seen in hands.</summary>
	[Property, Group( "Creation Engine" )] public Model DrawnModel { get; set; }

	/// <summary>The model that's seen while an actor has it put away.</summary>
	[Property, Group( "Creation Engine" )] public Model SheathedModel { get; set; }

	/// <summary>The bone of an actor that it's held by.</summary>
	[Property, Group( "Creation Engine" )] public string HandBone { get; set; }

	/// <summary>The bone of an actor that it's on while it's put away. Those without it never put it away.</summary>
	[Property, Group( "Creation Engine" )] public string SheathBone { get; set; }

	// What's seen in first person.
	[Property, Feature( "ViewModel" )] public Model ArmsModel { get; set; }
	[Property, Feature( "ViewModel" )] public Model ViewWeaponModel { get; set; }

	/// <summary>Where the arms are seen from.</summary>
	[Property, Feature( "ViewModel" )] public Vector3 ViewOrigin { get; set; }

	/// <summary>From the top to the bottom, in degrees.</summary>
	[Property, Feature( "ViewModel" )] public float ViewFieldOfView { get; set; } = 65;

	[Property, Feature( "ViewModel" )] public string IdleClip { get; set; }
	[Property, Feature( "ViewModel" )] public string DrawClip { get; set; }

	[Property, Group( "Sounds" )] public SoundEvent DrawSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent SheatheSound { get; set; }
	[Property, Group( "Sounds" )] public List<ImpactSound> ImpactSounds { get; set; } = [];

	int attackCount;
	MeleeAttack current;
	int nextHit, nextSwing;
	TimeSince sinceAttack, sinceShownAttack;
	MeleeAttack shown;
	TimeUntil nextRange, nextApproach;
	bool isDrawn;
	Model holderModel;
	FistGrip grip;

	/// <summary>How far it reaches from whoever swings it.</summary>
	public float Reach => Ballistics.Range;

	public CreationWeapon()
	{
		UsesAmmo = false;
		UsesClips = false;
		AttackDamageTags = ["melee"];
	}

	public override bool CanSecondaryAttack() => PowerAttack is not null && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		if ( Attacks.Count > 0 )
			Begin( attackCount++ % Attacks.Count );
	}

	public override void SecondaryAttack() => Begin( -1 );

	MeleeAttack AttackAt( int index ) => index < 0 ? PowerAttack : index < Attacks.Count ? Attacks[index] : null;

	void Begin( int index )
	{
		current = AttackAt( index );
		sinceAttack = 0;
		nextHit = 0;
		SetNextFire( current.Recovery / Speed );
		ShowAttack( index );
	}

	protected override void Think()
	{
		base.Think();
		UpdateAttack();
	}

	void UpdateAttack()
	{
		if ( current is null )
			return;

		float time = sinceAttack * Speed;
		while ( current is not null && nextHit < current.Hits.Count && time >= current.Hits[nextHit] )
		{
			nextHit++;
			Strike( current.Strength );
		}
		if ( current is not null && nextHit >= current.Hits.Count )
			current = null;
	}

	void Strike( float strength )
	{
		var ray = SwingRay;
		var hit = BulletTrace( ray, Reach, 0 ).Run();
		if ( !hit.Hit )
			hit = BulletTrace( ray, Math.Max( Reach - SwingRadius, 0 ), SwingRadius ).Run();
		if ( !hit.Hit )
			return;

		hit.Direction = ray.Forward;
		float damage = Ballistics.Damage * strength;
		ShootBullet( hit, damage, damage * ImpulsePerDamage, hitboxTags: false );
		ShootEffects( new ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface, ray.Position, NoEvents: true ) );
	}

	/// <summary>Swings are aimed from the eyes, not from the weapon.</summary>
	Ray SwingRay
	{
		get
		{
			if ( Holder is PlayerController player )
				return player.EyeTransform.ForwardRay;
			if ( Holder is not BaseNpc npc )
				return AimRay;

			var eye = npc.EyePosition;
			if ( !npc.Animation.IsValid() || !npc.Animation.IsLooking )
				return new Ray( eye, npc.WorldRotation.Forward );

			// The eyes of anything larger are out of reach.
			var target = npc.Animation.CalculateLookPosition();
			return new Ray( eye, (target.WithZ( Math.Min( target.z, eye.z ) ) - eye).Normal );
		}
	}

	/// <summary>
	/// NPCs of other games go up to a part of its range from the outside of whoever they're after, but then attack only
	/// with the middle of them in range. Nothing with a short one would ever be used.
	/// </summary>
	void UpdateNpcRange()
	{
		if ( Holder is not BaseCombatNpc npc || !npc.Animation.IsValid() || !nextRange )
			return;
		nextRange = RangeInterval;

		var target = npc.Animation.LookObject;
		bool reaches = target.IsValid() && BulletTrace( SwingRay, Reach * StrikeReach, SwingRadius ).Run().GameObject is { } hit && hit.IsValid() && hit.Root == target.Root;
		Npc = Npc with { MaxRange = reaches ? StrikeRange : ApproachRange };

		if ( !target.IsValid() || npc.ActiveSchedule is not CombatEngageSchedule || npc.Movement is not { } movement || !movement.IsValid() )
			return;

		// They'd go on for as long as they can get closer, or go around like they would with a gun.
		bool isMoving = movement.Status == MovementLayer.MovementStatus.Moving;
		if ( reaches && isMoving )
			movement.Stop();

		// The outside of something large can still be too far from the rest of it.
		if ( !reaches && !isMoving && nextApproach )
		{
			movement.MoveTo( target.WorldPosition, ApproachRange, movement.RunSpeed, target );
			nextApproach = ApproachInterval;
		}
	}

	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius ) =>
		base.BulletTrace( ray, distance, radius ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller" );

	/// <summary>
	/// Hurt someone that an actor has hit with it.
	/// </summary>
	public void StrikeFor( BaseNpc npc, GameObject target, Vector3 position, float strength )
	{
		var damage = new DamageInfo( Ballistics.Damage * strength, npc.GameObject, GameObject ) { Position = position, Origin = npc.EyePosition };
		damage.Tags.Add( "melee" );
		target.GetComponent<IDamageable>()?.OnDamage( damage );

		var direction = (position - npc.EyePosition).Normal;
		ShootEffects( new ShotEffect( position, true, -direction, target, Surface.FindByName( "flesh" ), npc.EyePosition, NoEvents: true ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowAttack( int index )
	{
		if ( AttackAt( index ) is not { } attack )
			return;
		ShowSwings( attack );
		if ( IsHeldByOther )
			PostWeaponEvent( WeaponEvents.Attack );
		if ( ViewModel.IsValid() && ViewModel.GetComponent<CreationWeaponView>() is { } view )
			view.Play( attack.Clip, attack.Start, attack.Duration, Speed );
	}

	/// <summary>
	/// Let an attack be heard as it's made.
	/// </summary>
	public void ShowSwings( MeleeAttack attack )
	{
		shown = attack;
		sinceShownAttack = 0;
		nextSwing = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		ShowLoose();
		// Nothing but a player has it think.
		if ( Holder is not PlayerController && Networking.IsHost )
		{
			UpdateAttack();
			UpdateNpcRange();
		}
		UpdateSwings();
		UpdateDrawn();
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		ShowLoose();
	}

	void ShowLoose()
	{
		if ( GetComponent<ModelRenderer>( true ) is { } loose )
			loose.Enabled = !IsHeld;
	}

	void UpdateSwings()
	{
		if ( shown is null )
			return;
		for ( float time = sinceShownAttack * Speed; nextSwing < shown.Swings.Count && time >= shown.Swings[nextSwing]; nextSwing++ )
		{
			if ( !Application.IsDedicatedServer )
				PlayAttackSound();
			if ( !IsHeldByOther )
				PostWeaponEvent( WeaponEvents.Attack );
		}
		if ( nextSwing >= shown.Swings.Count )
			shown = null;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( Application.IsDedicatedServer || !shot.Hit )
			return;
		if ( FindImpactSound( shot.Surface ) is { } sound )
			Sound.Play( sound, shot.HitPosition );
		ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ) );
	}

	SoundEvent FindImpactSound( Surface surface )
	{
		const int MaxDepth = 8;
		for ( int depth = 0; surface.IsValid() && depth < MaxDepth; depth++ )
		{
			if ( ImpactSounds.FirstOrDefault( x => x.Surface == surface.ResourceName ) is { } impact )
				return impact.Sound;
			surface = surface.GetBaseSurface();
		}
		return ImpactSounds.FirstOrDefault( x => x.Surface == "default" )?.Sound;
	}

	protected override void OnHolstered()
	{
		Cancel();
		base.OnHolstered();
	}

	/// <summary>
	/// Forget about any attack that's been started.
	/// </summary>
	public void Cancel() => current = shown = null;

	protected override bool OnDrop()
	{
		const float Forward = 32, Throw = 200, Rise = 100;

		if ( !CanDrop )
			return false;
		var player = Owner;
		if ( !player.IsValid() )
			return base.OnDrop();

		var eye = player.EyeTransform;
		Network.DropOwnership();
		GameObject.SetParent( null, true );
		GameObject.Enabled = true;
		WorldPosition = eye.Position + eye.Forward * Forward;
		if ( GetComponent<Rigidbody>( true ) is { } body )
			body.Velocity = player.Velocity + eye.Forward * Throw + Vector3.Up * Rise;
		return true;
	}

	/// <summary>Whether it's held by an NPC of another game, whose attacks come with a swing of their own.</summary>
	bool IsHeldByOther => Holder is BaseNpc and not CreationNpc;

	// Actors put it away, which is up to their stance.
	bool WantsDrawn => Holder is not CreationNpc npc || npc.IsArmed;

	protected override void CreateWorldModel()
	{
		DestroyWorldModel();
		var renderer = HolderRenderer;
		if ( !renderer.IsValid() )
			return;

		isDrawn = WantsDrawn;
		holderModel = renderer.Model;
		bool isActor = Holder is CreationNpc;
		grip = isActor ? null : FistGrip.Find( holderModel );
		var bone = isActor ? renderer.GetBoneObject( isDrawn ? HandBone : SheathBone ) ?? renderer.GetBoneObject( HandBone )
			: grip is not null ? renderer.GetBoneObject( grip.HandBone ) : renderer.GetBoneObject( HoldBone );

		WorldModel = new GameObject( bone ?? renderer.GameObject, true, DisplayName );
		WorldModel.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		if ( isActor )
			WorldModel.LocalTransform = new Transform( 0, Units.Facing.Inverse );
		WorldModel.AddComponent<ModelRenderer>().Model = isDrawn || SheathedModel is null ? DrawnModel : SheathedModel;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( grip is not null && WorldModel.IsValid() && HolderRenderer is { } renderer && renderer.IsValid() && grip.Find( renderer ) is { } held )
			WorldModel.WorldTransform = held;
	}

	void UpdateDrawn()
	{
		// Holders from other mounts can be without their models for a while.
		bool changed = !WorldModel.IsValid() || isDrawn != WantsDrawn || HolderRenderer is { } renderer && renderer.Model != holderModel;
		if ( !IsActive || !IsHeld || !changed )
			return;

		bool wasDrawn = isDrawn, wasShown = WorldModel.IsValid();
		CreateWorldModel();
		if ( wasShown && wasDrawn != isDrawn && !Application.IsDedicatedServer && (isDrawn ? DrawSound : SheatheSound) is { } sound )
			GameObject.PlaySound( sound );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( !Application.IsDedicatedServer && Holder is PlayerController && DrawSound is not null )
			GameObject.PlaySound( DrawSound );
	}

	protected override void CreateViewModel()
	{
		if ( ViewModel.IsValid() || IsProxy || Holder is not PlayerController || ArmsModel is null )
			return;

		var go = new GameObject( GameObject, false, $"{DisplayName} (view)" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		go.Tags.Add( "firstperson", "viewmodel" );
		go.AddComponent<CreationWeaponView>().Build( this );
		go.Enabled = true;
		ViewModel = go;
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( ViewModel.IsValid() && ViewModel.GetComponent<CreationWeaponView>() is { } model )
			model.Place( camera, view );
	}
}

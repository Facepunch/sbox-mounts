using Sandbox.Npcs;

namespace CreationEngine;

/// <summary>
/// A weapon that's made ready for as long as the first attack is held, and that's shot by letting go of it. The second
/// attack puts it down again, and reloading changes what's shot. Those that can't hold on to it shoot once it's ready.
/// </summary>
[Title( "Creation Engine Ranged Weapon" )]
[Category( "Creation Engine" )]
public sealed class CreationRangedWeapon : CreationWeapon
{
	public enum Stage { Idle, Drawing, Held, Releasing }

	/// <summary>How much of its power an arrow has that's let go as soon as it can be.</summary>
	const float MinPower = 0.35f;

	/// <summary>How long others aim for.</summary>
	const float AimTime = 0.3f;

	/// <summary>How many times a second something that goes on hurts.</summary>
	const float TickRate = 5;

	/// <summary>How long others go on for.</summary>
	const float ContinuousTime = 2;

	/// <summary>How far away from the eyes what's shot starts.</summary>
	const float LaunchDistance = 8;

	const string QuiverBone = "QUIVER";

	// The hand that pulls the string for players, whose bodies have no animations for it.
	const string PullBone = "hand_L", PullIk = "ik.hand_left";

	/// <summary>How far the wrist is behind the string that the fingers pull.</summary>
	const float PullReach = 5;

	/// <summary>How long it takes the hand to get to the string.</summary>
	const float PullEase = 0.2f;

	[Property, Group( "Creation Engine" )] public RangedAttack Attack { get; set; } = new();

	/// <summary>Everything that it can shoot, the first of which comes along with it. Empty if it needs nothing.</summary>
	[Property, Group( "Creation Engine" )] public List<CreationAmmo> Ammo { get; set; } = [];

	/// <summary>Which of those it's shooting.</summary>
	[Property, Sync, Group( "Creation Engine" )] public int AmmoIndex { get; set; }

	/// <summary>What it shoots if it needs nothing to.</summary>
	[Property, Group( "Creation Engine" )] public ProjectileInfo Spell { get; set; }

	/// <summary>Whether it goes on for as long as it's held, and is as much for every second.</summary>
	[Property, Group( "Creation Engine" )] public bool IsContinuous { get; set; }

	/// <summary>Whether it's stronger the longer it's drawn.</summary>
	[Property, Group( "Creation Engine" )] public bool HasPower { get; set; }

	/// <summary>The game that bodies from elsewhere have their animations from, and the kind of weapon that they're for.</summary>
	[Property, Group( "Creation Engine" )] public string Mount { get; set; }
	[Property, Group( "Creation Engine" )] public string BodyStyle { get; set; }

	/// <summary>The model that moves as it's drawn, in third and in first person.</summary>
	[Property, Group( "Creation Engine" )] public Model RigModel { get; set; }
	[Property, Feature( "ViewModel" )] public Model ViewRigModel { get; set; }

	/// <summary>The bones that what's about to be shot is on, for actors and in first person.</summary>
	[Property, Group( "Creation Engine" )] public string ArrowBone { get; set; }
	[Property, Feature( "ViewModel" )] public string ViewArrowBone { get; set; }

	/// <summary>Where that is for those without such a bone, from the weapon.</summary>
	[Property, Group( "Creation Engine" )] public Transform ArrowPlace { get; set; } = global::Transform.Zero;

	/// <summary>Where a spell comes from, from the weapon.</summary>
	[Property, Group( "Creation Engine" )] public Vector3 TipPosition { get; set; }

	// What's played by its model, as the arms play theirs.
	[Property, Group( "Creation Engine" )] public string RigRest { get; set; }
	[Property, Group( "Creation Engine" )] public string RigDraw { get; set; }
	[Property, Group( "Creation Engine" )] public string RigHold { get; set; }
	[Property, Group( "Creation Engine" )] public string RigRelease { get; set; }

	[Property, Group( "Sounds" )] public List<TimedSound> DrawSounds { get; set; } = [];
	[Property, Group( "Sounds" )] public List<TimedSound> ReleaseSounds { get; set; } = [];

	/// <summary>What's seen of it in someone's hands.</summary>
	sealed class Held
	{
		public GameObject Root;
		public SkinnedModelRenderer Rig;
		public ModelRenderer Arrow;
		public ModelRenderer Quiver;
		public bool IsView;

		/// <summary>The bone that what's about to be shot is on while it's put in.</summary>
		public GameObject LoadBone;
	}

	readonly List<Held> held = [];

	// What whoever controls it has it do.
	Stage stage;
	TimeSince sinceStage;
	float power;
	bool hasReleased, needsPress;
	TimeUntil nextTick;
	GameObject target;

	// What everyone sees it do.
	Stage shown;
	TimeSince sinceShown;
	bool isPulling;
	readonly List<SoundHandle> playing = [];
	int nextSound;

	// What animates a body that isn't from the game, and one that can't be.
	BodyMoves bodyMoves;
	BodyAnimator animator;
	(SkinnedModelRenderer Body, Model Model, Sandbox.Animation.Graph Graph) unanimated;
	TimeSince sinceAnimated;

	// The body that's pulling the string, and where its hand was before that.
	SkinnedModelRenderer puller;
	TimeSince sincePull;
	Transform pullStart;

	public CreationRangedWeapon()
	{
		UsesClips = false;
		AttackDamageTags = ["bullet", "arrow"];
	}

	public override bool IsAttacking => stage != Stage.Idle;

	CreationAmmo CurrentAmmo => Ammo.Count > 0 ? Ammo[Math.Clamp( AmmoIndex, 0, Ammo.Count - 1 )] : null;
	ProjectileInfo CurrentProjectile => CurrentAmmo?.Projectile ?? Spell;

	/// <summary>How fast what it's shooting is, or zero if it's there at once.</summary>
	public float ProjectileSpeed => CurrentProjectile is { IsBeam: false } projectile ? projectile.Speed : 0;
	public float ProjectileGravity => CurrentProjectile?.Gravity ?? 0;

	/// <summary>How long it takes others to shoot it.</summary>
	float ShotTime => Attack.DrawTimeAt( Speed ) + AimTime + Attack.Recovery / ReleaseRate +(IsContinuous ? ContinuousTime : 0);

	/// <summary>Where what it shoots is seen to come from, or null if it's not seen.</summary>
	public Vector3? SeenOrigin
	{
		get
		{
			bool isFirstPerson = Holder is PlayerController { ThirdPerson: false } && !IsProxy;
			if ( held.FirstOrDefault( x => x.Root.IsValid() && x.IsView == isFirstPerson ) is not { } seen )
				return null;
			return seen.Arrow.IsValid() ? seen.Arrow.WorldPosition : seen.Root.WorldTransform.PointToWorld( TipPosition );
		}
	}

	public override bool CanPrimaryAttack() => stage == Stage.Idle && !needsPress && base.CanPrimaryAttack();

	public override bool CanSecondaryAttack() => stage is Stage.Drawing or Stage.Held;

	public override bool CanReload() => false;

	public override void PrimaryAttack()
	{
		target = (Holder as BaseNpc)?.Animation is { } animation && animation.IsValid() ? animation.LookObject : null;
		SetStage( Stage.Drawing );
	}

	public override void SecondaryAttack()
	{
		needsPress = true;
		SetStage( Stage.Idle );
	}

	public override void DryFire()
	{
		base.DryFire();
		ChangeAmmo();
	}

	/// <summary>
	/// Change to the next of those that there are any of.
	/// </summary>
	void ChangeAmmo()
	{
		for ( int i = 1; i < Ammo.Count; i++ )
		{
			int index = (AmmoIndex + i) % Ammo.Count;
			if ( GetReserveAmmo( Ammo[index] ) <= 0 )
				continue;
			AmmoIndex = index;
			return;
		}
	}

	/// <summary>
	/// Have it shoot some of its ammunition.
	/// </summary>
	public void SelectAmmo( string path )
	{
		int index = Ammo.FindIndex( x => x.ResourcePath == path );
		if ( index >= 0 )
			AmmoIndex = index;
	}

	protected override void Think()
	{
		base.Think();
		if ( !Input.Down( "attack1" ) )
			needsPress = false;
		if ( stage == Stage.Idle && Input.Pressed( "reload" ) )
			ChangeAmmo();
		UpdateStage( Input.Down( "attack1" ) );
	}

	void SetStage( Stage next )
	{
		stage = next;
		sinceStage = 0;
		hasReleased = false;
		nextTick = 0;
		ShowStage( next );
	}

	/// <param name="isWanted">Whether it should go on being held.</param>
	void UpdateStage( bool isWanted )
	{
		switch ( stage )
		{
			case Stage.Drawing:
				float ready = Attack.DrawTimeAt( Speed );
				if ( sinceStage >= ready )
				{
					power = 1;
					SetStage( Stage.Held );
				}
				else if ( HasPower && !isWanted && sinceStage >= Attack.NockTime )
				{
					power = MathX.Lerp( MinPower, 1, (sinceStage - Attack.NockTime) / Math.Max( ready - Attack.NockTime, 0.01f ) );
					SetStage( Stage.Releasing );
				}
				break;

			case Stage.Held:
				if ( IsContinuous && nextTick )
				{
					nextTick = 1 / TickRate;
					Shoot();
				}
				if ( !isWanted )
					SetStage( Stage.Releasing );
				break;

			case Stage.Releasing:
				if ( !hasReleased && sinceStage >= Attack.ReleaseTime / ReleaseRate )
				{
					hasReleased = true;
					if ( !IsContinuous )
						Shoot();
				}
				if ( sinceStage >= Attack.Recovery / ReleaseRate )
				{
					stage = Stage.Idle;
					SetNextFire( 0 );
				}
				break;
		}
	}

	void Shoot()
	{
		if ( !TakePrimaryAmmo() )
			return;
		TimeSinceShoot = 0;
		if ( IsHeldByOther )
			PostWeaponEvent( WeaponEvents.Attack );
		LaunchHost( ShotRay, power, AmmoIndex );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void LaunchHost( Ray ray, float power, int index )
	{
		var ammo = Ammo.Count > 0 ? Ammo[Math.Clamp( index, 0, Ammo.Count - 1 )] : null;
		if ( (ammo?.Projectile ?? Spell) is not { } projectile )
			return;

		// What's drawn for longer flies faster, and hurts more.
		power = HasPower ? Math.Clamp( power, MinPower, 1 ) : 1;
		float damage = (Ballistics.Damage + (ammo?.Damage ?? 0)) * power / (IsContinuous ? TickRate : 1);
		if ( projectile.IsBeam )
			CreationProjectile.LaunchBeam( this, Attacker, projectile, damage, ray );
		else
			CreationProjectile.Launch( this, Attacker, projectile, damage, ray, power );
	}

	/// <summary>Shots are aimed from the eyes, not from the weapon.</summary>
	Ray ShotRay
	{
		get
		{
			if ( Holder is PlayerController player )
			{
				var eye = player.EyeTransform;
				var aim = AimRay;
				var forward = eye.Forward;
				if ( player.ThirdPerson )
				{
					var seen = BulletTrace( aim, Ballistics.Range, 0 ).Run();
					forward = (seen.EndPosition - eye.Position).Normal;
				}
				return new Ray( eye.Position + forward * LaunchDistance, forward );
			}
			if ( Holder is not BaseNpc npc )
				return AimRay;

			var start = npc.EyePosition;
			var direction = npc.WorldRotation.Forward;
			if ( target.IsValid() && BaseNpc.IsLiveTarget( target ) )
				direction = AimAt( start, npc is CreationNpc actor ? actor.AimPointOf( target ) : MiddleOf( target ), BaseNpc.GetVelocity( target ) );
			return new Ray( start + direction * LaunchDistance, direction.WithAimCone( CurrentSpread.x, CurrentSpread.y ) );
		}
	}

	static Vector3 MiddleOf( GameObject target ) => Vector3.Lerp( target.WorldPosition, BaseNpc.CalculateEyePosition( target ), 0.7f );

	/// <summary>The way to aim for what's shot to get somewhere that's moving.</summary>
	Vector3 AimAt( Vector3 from, Vector3 to, Vector3 velocity )
	{
		if ( ProjectileSpeed > 0 )
		{
			float time = from.Distance( to ) / ProjectileSpeed;
			to += velocity * time + Vector3.Up * ProjectileGravity * time * time / 2;
		}
		return (to - from).Normal;
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowStage( Stage next )
	{
		// Those that go on can be heard until they end.
		foreach ( var sound in playing )
			sound?.Stop( 0.1f );
		playing.Clear();

		shown = next;
		sinceShown = 0;
		nextSound = 0;
		isPulling = false;
		(Holder as CreationNpc)?.ShowRanged( next switch { Stage.Drawing => CreationNpc.RangedPose.Draw, Stage.Held => CreationNpc.RangedPose.Hold, Stage.Releasing => CreationNpc.RangedPose.Release, _ => CreationNpc.RangedPose.None }, Attack.DrawTimeAt( Speed ) );

		switch ( next )
		{
			case Stage.Drawing:
				// It takes as long as the clip does, or longer for those that are charged.
				View?.Play( Attack.DrawClip, 0, Attack.DrawTimeAt( Speed ), 1, stays: true );
				PlayRigs( RigDraw ?? RigRest, 1, false );
				break;
			case Stage.Held:
				View?.Hold( Attack.HoldClip );
				PlayRigs( RigHold ?? RigRest, 1, true );
				break;
			case Stage.Releasing:
				float rate = ReleaseRate;
				View?.Play( Attack.ReleaseClip, 0, Attack.ReleaseDuration, rate );
				PlayRigs( RigRelease ?? RigRest, rate, false );
				if ( !IsHeldByOther && !IsContinuous )
					PostWeaponEvent( WeaponEvents.Attack );
				break;
			default:
				View?.Idle();
				PlayRigs( RigRest, 1, true );
				break;
		}
	}

	/// <summary>Slower bows take longer to draw, but not to let go.</summary>
	float ReleaseRate => HasPower ? 1 : Speed;

	void PlayRigs( string clip, float rate, bool looping )
	{
		foreach ( var rig in held.Select( x => x.Rig ).Where( x => x.IsValid() ) )
			PlayRig( rig, clip, rate, looping );
	}

	static void PlayRig( SkinnedModelRenderer rig, string clip, float rate, bool looping )
	{
		if ( string.IsNullOrEmpty( clip ) )
			return;
		rig.PlaybackRate = rate;
		rig.Sequence.Blending = true;
		rig.Sequence.Looping = looping;
		rig.Sequence.Name = clip;
		rig.Sequence.Time = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsUnattended && IsHeld )
			UpdateStage( stage != Stage.Held || sinceStage < (IsContinuous ? ContinuousTime : AimTime) );
		UpdateShown();
		UpdateHeld();
		if ( animator is not null && animator.Body != HolderRenderer )
			StopAnimating();

		// What there is of it is told by its type.
		if ( CurrentAmmo is { } ammo && PrimaryAmmoType != ammo )
			PrimaryAmmoType = ammo;
	}

	void UpdateShown()
	{
		if ( shown == Stage.Drawing && !isPulling && sinceShown >= Attack.NockTime )
		{
			isPulling = true;
			View?.SetRate( Speed );
			foreach ( var rig in held.Select( x => x.Rig ).Where( x => x.IsValid() ) )
				rig.PlaybackRate = Speed;
		}
		if ( shown == Stage.Releasing && sinceShown >= Attack.ReleaseDuration / ReleaseRate )
		{
			shown = Stage.Idle;
			PlayRigs( RigRest, 1, true );
		}

		var sounds = shown switch { Stage.Drawing => DrawSounds, Stage.Releasing => ReleaseSounds, _ => null };
		if ( sounds is null || Application.IsDedicatedServer )
			return;
		for ( ; nextSound < sounds.Count && sinceShown >= sounds[nextSound].Time; nextSound++ )
		{
			var sound = GameObject.PlaySound( sounds[nextSound].Sound );
			if ( sounds[nextSound].IsCut )
				playing.Add( sound );
		}
	}

	/// <summary>Whether what's about to be shot is seen.</summary>
	bool ShowsArrow => CurrentAmmo is not null && shown switch
	{
		Stage.Drawing => Attack.ReattachTime > 0 || sinceShown >= Attack.AttachTime,
		Stage.Held => true,
		Stage.Releasing => sinceShown < Attack.ReleaseTime / ReleaseRate || Attack.ReattachTime > 0 && sinceShown >= Attack.ReattachTime / ReleaseRate,
		_ => Attack.ReattachTime > 0
	} && (shown == Stage.Releasing && sinceShown < Attack.ReleaseTime / ReleaseRate || IsProxy || HasPrimaryAmmo());

	/// <summary>How much of what's about to be shot is in the hand that puts it in, and not in place.</summary>
	float Loading
	{
		get
		{
			const float Ease = 0.2f;
			float time = sinceShown * ReleaseRate;
			return shown == Stage.Releasing && time >= Attack.ReattachTime ? Math.Clamp( (Attack.LoadTime - time) / Ease, 0, 1 ) : 0;
		}
	}

	void UpdateHeld()
	{
		RemoveHeld( false );
		foreach ( var seen in held )
		{
			if ( seen.Arrow.IsValid() )
			{
				seen.Arrow.Enabled = ShowsArrow;
				if ( CurrentAmmo is { } ammo && seen.Arrow.Model != ammo.HeldModel )
					seen.Arrow.Model = ammo.HeldModel;
				if ( seen.LoadBone.IsValid() )
					View?.Follow( seen.Arrow.GameObject, seen.LoadBone, Loading );
			}
			if ( seen.Quiver.IsValid() && CurrentAmmo is { } kept && seen.Quiver.Model != kept.QuiverModel )
				seen.Quiver.Model = kept.QuiverModel;
		}
	}

	internal override void AddHeld( GameObject go, Model model, SkinnedModelRenderer holder )
	{
		bool isView = ViewModel == holder.GameObject || holder.GetComponent<CreationWeaponView>() is not null;
		var seen = new Held { Root = go, IsView = isView };
		held.Add( seen );

		if ( (isView ? ViewRigModel ?? RigModel : RigModel) is { } rig )
		{
			seen.Rig = go.AddComponent<SkinnedModelRenderer>();
			seen.Rig.Model = rig;
			seen.Rig.UseAnimGraph = false;
			PlayRig( seen.Rig, RigRest, 1, true );
		}
		else
		{
			base.AddHeld( go, model, holder );
		}

		if ( Ammo.Count == 0 )
			return;

		// What's put in as it's let go is on the weapon itself, apart from that.
		bool isLoaded = isView && Attack.LoadTime > 0;
		seen.LoadBone = isLoaded ? holder.GetBoneObject( ViewArrowBone ) : null;
		var bone = isLoaded ? null : isView ? ViewArrowBone : Holder is CreationNpc ? ArrowBone : null;
		var arrow = string.IsNullOrEmpty( bone ) || holder.GetBoneObject( bone ) is not { } boneObject ? null : AddAttachment( boneObject, "Arrow" );
		if ( arrow is null )
		{
			arrow = AddAttachment( go, "Arrow" );
			arrow.LocalTransform = ArrowPlace;
		}
		seen.Arrow = arrow.AddComponent<ModelRenderer>();
		seen.Arrow.Model = CurrentAmmo.HeldModel;
		seen.Arrow.Enabled = ShowsArrow;

		if ( Holder is CreationNpc && !isView && holder.GetBoneObject( QuiverBone ) is { } back )
		{
			seen.Quiver = AddAttachment( back, "Quiver" ).AddComponent<ModelRenderer>();
			seen.Quiver.Model = CurrentAmmo.QuiverModel;
		}
	}

	/// <summary>
	/// What's seen of it can be on other bones than it's on itself, so it doesn't go along with it.
	/// </summary>
	/// <param name="all">Whether to remove it from where it's still held as well, but not from first person, which stays.</param>
	void RemoveHeld( bool all )
	{
		for ( int i = held.Count - 1; i >= 0; i-- )
		{
			if ( held[i].Root.IsValid() && (!all || held[i].IsView) )
				continue;
			if ( held[i].Arrow.IsValid() ) held[i].Arrow.GameObject.Destroy();
			if ( held[i].Quiver.IsValid() ) held[i].Quiver.GameObject.Destroy();
			held.RemoveAt( i );
		}
	}

	protected override void OnDisabled()
	{
		// It can be disabled for a moment while it stays in hand, as it's picked up by others. What's seen of it is made
		// again after that, which it only is if it's gone.
		StopAnimating();
		LetGoOfString();
		DestroyWorldModel();
		RemoveHeld( true );
		base.OnDisabled();
	}

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( AnimateBody( body ) )
			return;

		bool isPulled = HasPower && shown is Stage.Drawing or Stage.Held && (shown != Stage.Drawing || sinceShown >= Attack.AttachTime);
		if ( !isPulled || body.Animation.Graph is null || !body.Animation.IsValid || StringHand( body ) is not { } hand )
		{
			LetGoOfString();
			return;
		}

		if ( puller != body )
		{
			LetGoOfString();
			puller = body;
			sincePull = 0;
			pullStart = body.Model.Bones.AllBones.FirstOrDefault( x => x.Name == PullBone ) is { } bone && body.TryGetBoneTransform( bone, out var start )
				? body.WorldTransform.ToLocal( start ) : hand;
		}

		float reached = Math.Clamp( sincePull / PullEase, 0, 1 );
		body.Animation.Parameters.TrySet( PullIk, new Transform( Vector3.Lerp( pullStart.Position, hand.Position, reached ), Rotation.Slerp( pullStart.Rotation, hand.Rotation, reached ) ) );
		body.Animation.Parameters.TrySet( $"{PullIk}.enabled", true );
	}

	/// <summary>
	/// Have a body do what the game's own do, if it can.
	/// </summary>
	bool AnimateBody( SkinnedModelRenderer body )
	{
		if ( animator is not null && (animator.Body != body || !animator.IsActive) )
			StopAnimating();
		if ( !IsActive || Application.IsDedicatedServer || string.IsNullOrEmpty( BodyStyle ) || unanimated == (body, body.Model, body.Animation.Graph) )
			return false;

		if ( animator is null )
		{
			// It's not known yet whether a body can be while it isn't animated at all, or while the game is still being mounted.
			if ( !body.Animation.IsValid || (bodyMoves = BodyMoves.Find( Mount, BodyStyle )) is null )
				return false;
			LetGoOfString();
			animator = BodyAnimator.Start( bodyMoves, body );
			if ( animator is null )
			{
				unanimated = (body, body.Model, body.Animation.Graph);
				return false;
			}
			sinceAnimated = 0;
		}

		var (from, to) = (Attack, bodyMoves.Timing);
		switch ( shown )
		{
			case Stage.Drawing:
				float time = sinceShown < from.NockTime ? sinceShown : from.NockTime + (sinceShown - from.NockTime) * Speed;
				animator.Update( BodyMoves.Pose.Draw, Remap( time, from.NockTime, from.DrawTime, to.NockTime, to.DrawTime ) );
				break;
			case Stage.Held:
				animator.Update( BodyMoves.Pose.Hold, sinceShown );
				break;
			case Stage.Releasing:
				animator.Update( BodyMoves.Pose.Release, Remap( sinceShown * ReleaseRate, from.ReleaseTime, from.ReleaseDuration, to.ReleaseTime, to.ReleaseDuration ) );
				break;
			default:
				animator.Update( BodyMoves.Pose.Idle, sinceAnimated );
				break;
		}

		// Those on ladders or in seats are turned by what they're on.
		if ( Holder is PlayerController { Mode: Sandbox.Movement.MoveModeWalk } player )
			animator.Follow( player.EyeTransform.Rotation.Yaw(), player.RotationAngleLimit );
		return true;
	}

	/// <summary>From when something happens in one animation to when it does in another, along with when they end.</summary>
	static float Remap( float time, float middle, float end, float newMiddle, float newEnd ) =>
		time < middle ? time / middle * newMiddle : newMiddle + (time - middle) / Math.Max( end - middle, 0.01f ) * (newEnd - newMiddle);

	void StopAnimating()
	{
		unanimated = default;
		if ( animator is null )
			return;
		animator.Stop();
		animator = null;

		// What's seen of it can stay, and goes back to where it's held by those who aren't animated.
		if ( !WorldModel.IsValid() )
			return;
		WorldModel.LocalTransform = new Transform( 0, GripRotation );
		if ( held.FirstOrDefault( x => !x.IsView && x.Root == WorldModel ) is { } seen && seen.Arrow.IsValid() )
			seen.Arrow.LocalTransform = ArrowPlace;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( animator is null || !WorldModel.IsValid() || animator.Body != HolderRenderer || animator.FindHeld() is not { } places )
			return;

		// Bones are what's animated, and have axes of their own.
		var onBone = new Transform( 0, Units.Facing.Inverse );
		WorldModel.WorldTransform = places.Bow.ToWorld( onBone );
		if ( held.FirstOrDefault( x => !x.IsView && x.Root == WorldModel ) is { } seen && seen.Arrow.IsValid() )
			seen.Arrow.WorldTransform = places.Arrow.ToWorld( onBone );
	}

	protected override void OnHolstered()
	{
		StopAnimating();
		base.OnHolstered();
	}

	/// <summary>
	/// Where the hand of a body that pulls the string is, from that body: behind the arrow, with the thumb up.
	/// </summary>
	Transform? StringHand( SkinnedModelRenderer body )
	{
		if ( held.FirstOrDefault( x => !x.IsView && x.Root.IsValid() ) is not { Arrow: { Model: not null } arrow } seen || !arrow.IsValid() )
			return null;

		// Arrows point forward, and end where the string is.
		var place = arrow.WorldTransform;
		var nock = place.PointToWorld( new Vector3( arrow.Model.Bounds.Mins.x, 0, 0 ) );
		var ahead = place.Rotation.Forward;
		var palm = Vector3.Cross( ahead, seen.Root.WorldRotation.Forward );
		return body.WorldTransform.ToLocal( new Transform( nock - ahead * PullReach, Rotation.LookAt( ahead, palm ) ) );
	}

	void LetGoOfString()
	{
		if ( puller.IsValid() )
			puller.Animation.Parameters.TrySet( $"{PullIk}.enabled", false );
		puller = null;
	}

	public override void Cancel()
	{
		LetGoOfString();
		stage = shown = Stage.Idle;
		foreach ( var sound in playing )
			sound?.Stop( 0.1f );
		playing.Clear();
	}

	/// <summary>
	/// NPCs of other games only wait for as long as their weapon has them.
	/// </summary>
	internal void SetUpNpcUse( float minRange, float maxRange ) =>
		Npc = Npc with { MinRange = minRange, MaxRange = maxRange, BurstMin = 1, BurstMax = 1, RestMin = ShotTime, RestMax = ShotTime + 0.5f, SpreadScale = 1 };

	/// <summary>
	/// Have an actor shoot someone, if it can.
	/// </summary>
	public bool ShootAt( GameObject victim )
	{
		if ( !FirePrimary() )
			return false;
		target = victim;
		return true;
	}
}

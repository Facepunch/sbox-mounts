using Sandbox.Engine.Resources;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace CreationEngine;

/// <summary>
/// The sound of a weapon hitting a surface.
/// </summary>
public sealed class ImpactSound
{
	/// <summary>The surface's name.</summary>
	public string Surface { get; set; }
	public SoundEvent Sound { get; set; }

	/// <summary>The sound that's for a surface, or for what it's like, or null if there's none.</summary>
	public static SoundEvent Find( List<ImpactSound> sounds, Surface surface )
	{
		const int MaxDepth = 8;
		for ( int depth = 0; surface.IsValid() && depth < MaxDepth; depth++ )
		{
			if ( sounds.FirstOrDefault( x => x.Surface == surface.ResourceName ) is { } impact )
				return impact.Sound;
			surface = surface.GetBaseSurface();
		}
		return sounds.FirstOrDefault( x => x.Surface == "default" )?.Sound;
	}
}

/// <summary>
/// A weapon that's held by players and actors alike, and what's seen of it.
/// </summary>
public abstract class CreationWeapon : BaseCombatWeapon
{
	protected const float ImpulsePerDamage = 250;

	/// <summary>How fast its attacks are.</summary>
	[Property, Group( "Creation Engine" )] public float Speed { get; set; } = 1;

	[Property, Group( "Creation Engine" )] public bool CanDrop { get; set; } = true;

	/// <summary>The model that lies in the world, and that's seen in hands.</summary>
	[Property, Group( "Creation Engine" )] public Model DrawnModel { get; set; }

	/// <summary>The model that's seen while an actor has it put away.</summary>
	[Property, Group( "Creation Engine" )] public Model SheathedModel { get; set; }

	/// <summary>The bone of an actor that it's held by.</summary>
	[Property, Group( "Creation Engine" )] public string HandBone { get; set; }

	/// <summary>The bone of an actor that it's on while it's put away. Those without it never put it away.</summary>
	[Property, Group( "Creation Engine" )] public string SheathBone { get; set; }

	/// <summary>How it's turned in the fist of a body that it wasn't made for, from a blade that points out of it.</summary>
	[Property, Group( "Creation Engine" )] public Rotation GripRotation { get; set; } = Rotation.Identity;

	/// <summary>The game that bodies from elsewhere have their animations from, and the kind of weapon that they're for.</summary>
	[Property, Group( "Creation Engine" )] public string Mount { get; set; }
	[Property, Group( "Creation Engine" )] public string BodyStyle { get; set; }

	// What's seen in first person.
	[Property, Feature( "ViewModel" )] public Model ArmsModel { get; set; }
	[Property, Feature( "ViewModel" )] public Model ViewWeaponModel { get; set; }

	/// <summary>The bone that the arms are seen from.</summary>
	[Property, Feature( "ViewModel" )] public string ViewBone { get; set; }

	/// <summary>From the top to the bottom, in degrees.</summary>
	[Property, Feature( "ViewModel" )] public float ViewFieldOfView { get; set; } = 65;

	[Property, Feature( "ViewModel" )] public string IdleClip { get; set; }
	[Property, Feature( "ViewModel" )] public string DrawClip { get; set; }

	[Property, Group( "Sounds" )] public SoundEvent DrawSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent SheatheSound { get; set; }
	[Property, Group( "Sounds" )] public List<ImpactSound> ImpactSounds { get; set; } = [];

	/// <summary>How long it takes until what animates a body is looked for again, if it wasn't there.</summary>
	const float SearchInterval = 0.1f;

	bool isDrawn;
	Model holderModel;
	FistGrip grip;

	// What animates a body that isn't from the game, and one that can't be.
	BodyMoves bodyMoves;
	BodyAnimator animator;
	(SkinnedModelRenderer Body, Model Model, Sandbox.Animation.Graph Graph) unanimated;
	TimeSince sinceAnimated;
	TimeUntil nextSearch;
	IDisposable animating;

	/// <summary>How far away whoever holds it can be from what they attack.</summary>
	public float Reach => Ballistics.Range;

	/// <summary>Whether it's attacking, which mustn't be interrupted.</summary>
	public virtual bool IsAttacking => false;

	/// <summary>
	/// Forget about any attack that's been started.
	/// </summary>
	public abstract void Cancel();

	/// <summary>Whether whoever holds it has nothing to have it think.</summary>
	protected bool IsUnattended => Holder is not PlayerController && Networking.IsHost;

	protected CreationWeaponView View => ViewModel.IsValid() ? ViewModel.GetComponent<CreationWeaponView>() : null;

	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius ) =>
		base.BulletTrace( ray, distance, radius ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller" );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		ShowLoose();
		UpdateDrawn();

		var body = HolderRenderer;
		if ( animator is not null && animator.Body != body )
			StopAnimating();

		// Only players have their bodies animated by what they hold.
		if ( IsHeldByOther && IsHeld && body.IsValid() )
			AnimateBody( body );
	}

	protected override void OnEnabled()
	{
		base.OnEnabled();
		ShowLoose();
	}

	protected override void OnDisabled()
	{
		StopAnimating();
		base.OnDisabled();
	}

	/// <summary>Whether a body that isn't from the game does what the game's own do.</summary>
	protected bool IsBodyAnimated => animator is not null;

	/// <summary>What a body that isn't from the game does with it and for how long, as it was animated, or null if that's nothing.</summary>
	/// <param name="moves">All that it can do.</param>
	private protected abstract (string Clip, float Time)? FindBodyClip( BodyMoves moves );

	/// <summary>Put what's about to be shot somewhere in the world, or back to where it is on the weapon.</summary>
	private protected virtual void PlaceArrow( Transform? place ) { }

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		AnimateBody( body );
	}

	/// <summary>
	/// Start to have a body do what the game's own do, if it can.
	/// </summary>
	void AnimateBody( SkinnedModelRenderer body )
	{
		if ( animator is not null && (animator.Body != body || !animator.IsActive) )
			StopAnimating();
		if ( !IsActive || Application.IsDedicatedServer || string.IsNullOrEmpty( BodyStyle ) || unanimated == (body, body.Model, body.Animation.Graph) )
			return;

		if ( animator is null )
		{
			// It's not known yet whether a body can be while it isn't animated at all, or while the game is still being mounted.
			if ( !body.Animation.IsValid || !nextSearch )
				return;
			bodyMoves = BodyMoves.Find( Mount, BodyStyle );
			if ( bodyMoves is null )
			{
				nextSearch = SearchInterval;
				return;
			}
			animator = BodyAnimator.Start( bodyMoves, body );
			if ( animator is null )
			{
				unanimated = (body, body.Model, body.Animation.Graph);
				return;
			}
			sinceAnimated = 0;

			// Holders say how they stand and where they look in updates of their own, in any order. Bones come after all of them.
			animating = Scene.AddHook( GameObjectSystem.Stage.UpdateBones, -1, UpdateAnimated, nameof( CreationWeapon ), "Animate the holder" );
		}
	}

	void UpdateAnimated()
	{
		if ( !IsActive || animator is not { IsActive: true } || animator.Body != HolderRenderer )
			return;

		var (clip, time) = FindBodyClip( bodyMoves ) ?? (null, sinceAnimated);
		animator.Update( clip, time, IsRaised );
		if ( !bodyMoves.IsSideways )
			return;

		// Those on ladders or in seats are turned by what they're on. NPCs turn by themselves, but not all of the way, and
		// only the host has a say in it.
		if ( Holder is PlayerController { Mode: Sandbox.Movement.MoveModeWalk } player )
			animator.Follow( player.EyeTransform.Rotation.Yaw(), player.RotationAngleLimit );
		else if ( Holder is BaseNpc { Animation: { IsLooking: true, TurnsBody: true } look } npc && look.IsValid() && IsRaised && Networking.IsHost )
			TurnNpc( npc, Rotation.LookAt( look.CalculateLookPosition() - npc.EyePosition ).Yaw() );
	}

	/// <summary>Turn an NPC as far as it has to for its body to be able to aim.</summary>
	void TurnNpc( BaseNpc npc, float yaw )
	{
		// What's simulated is turned by physics, and isn't where it's seen until the next step.
		var simulated = npc.GetComponent<Rigidbody>() is { MotionEnabled: true, PhysicsBody: { } body } && body.IsValid() ? body : null;
		float turn = animator.FindTurn( (simulated?.Rotation ?? npc.WorldRotation).Yaw(), yaw, 180 );
		if ( turn >= 0 )
			return;
		if ( simulated is not null )
			simulated.Rotation = Rotation.FromYaw( turn ) * simulated.Rotation;
		else
			npc.WorldRotation = Rotation.FromYaw( turn ) * npc.WorldRotation;
	}

	/// <summary>
	/// Whether it's held like the game's own do. NPCs who climb need their arms, and those at ease lower it
	/// if it's held like a rifle. Their other poses aren't any lower then.
	/// </summary>
	bool IsRaised
	{
		get
		{
			const float ClimbSpeed = 1;

			if ( Holder is not BaseNpc { Animation: { } state } || !state.IsValid() )
				return true;
			bool isClimbing = state.Traversal is { } link && (link == NavMeshLinkType.Ladder || link == NavMeshLinkType.Climb) && MathF.Abs( state.MoveVelocity.z ) > ClimbSpeed;
			bool isLowered = state.WeaponStance == AnimationLayer.WeaponStances.Lowered && HoldType == WeaponHolds.Rifle;
			return !isLowered && !isClimbing;
		}
	}

	void StopAnimating()
	{
		unanimated = default;
		if ( animator is null )
			return;
		animating?.Dispose();
		animating = null;
		animator.Stop();
		animator = null;

		// What's seen of it can stay, and goes back to where it's held by those who aren't animated.
		if ( !WorldModel.IsValid() )
			return;
		WorldModel.LocalTransform = new Transform( 0, GripRotation );
		PlaceArrow( null );
	}

	void ShowLoose()
	{
		if ( GetComponent<ModelRenderer>( true ) is { } loose )
			loose.Enabled = !IsHeld;
	}

	protected override void OnHolstered()
	{
		StopAnimating();
		Cancel();
		base.OnHolstered();
	}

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
	protected bool IsHeldByOther => Holder is BaseNpc and not CreationNpc;

	// Actors put it away, which is up to their stance.
	bool WantsDrawn => Holder is not CreationNpc npc || npc.IsArmed;

	/// <summary>Add what's seen of it in someone's hands.</summary>
	/// <param name="go">Where it's held.</param>
	/// <param name="model">The model, for those that are just that.</param>
	/// <param name="holder">Whose hands they are.</param>
	internal virtual void AddHeld( GameObject go, Model model, SkinnedModelRenderer holder )
	{
		go.AddComponent<ModelRenderer>().Model = model;
	}

	/// <summary>Put something that's made for a bone on it, or leave it where it is if there's no such bone.</summary>
	protected static GameObject AddAttachment( GameObject bone, string name )
	{
		var go = new GameObject( bone, true, name );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.LocalTransform = new Transform( 0, Units.Facing.Inverse );
		return go;
	}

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

		WorldModel = AddAttachment( bone ?? renderer.GameObject, DisplayName );
		if ( !isActor )
			WorldModel.LocalTransform = new Transform( 0, GripRotation );
		if ( isDrawn || SheathedModel is null )
			AddHeld( WorldModel, DrawnModel, renderer );
		else
			WorldModel.AddComponent<ModelRenderer>().Model = SheathedModel;
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( !WorldModel.IsValid() || HolderRenderer is not { } renderer || !renderer.IsValid() )
			return;

		if ( animator is not null && animator.Body == renderer && animator.FindHeld() is { } places )
		{
			// Bones are what's animated, and have axes of their own.
			var onBone = new Transform( 0, Units.Facing.Inverse );
			var place = places.Weapon.ToWorld( onBone );

			// Arms that do something else have it in the fist, which is only known of the right one.
			if ( animator.Raised < 1 && !bodyMoves.IsLeftHanded && grip?.Find( renderer ) is { } fist )
				place = BodyAnimator.Mix( fist.WithRotation( fist.Rotation * GripRotation ), place, animator.Raised );
			WorldModel.WorldTransform = place;
			if ( places.Arrow is { } arrow )
				PlaceArrow( arrow.ToWorld( onBone ) );
		}
		else if ( grip?.Find( renderer ) is { } held )
		{
			WorldModel.WorldTransform = held.WithRotation( held.Rotation * GripRotation );
		}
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

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		// It may have been used where it was.
		Cancel();
		base.OnAdded( inventory );
	}

	protected override void OnEquipped()
	{
		Cancel();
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

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view ) => View?.Place( camera, view );
}

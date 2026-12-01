using Sandbox.Npcs;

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

	bool isDrawn;
	Model holderModel;
	FistGrip grip;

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

	protected override void OnHolstered()
	{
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
		if ( grip is not null && WorldModel.IsValid() && HolderRenderer is { } renderer && renderer.IsValid() && grip.Find( renderer ) is { } held )
			WorldModel.WorldTransform = held.WithRotation( held.Rotation * GripRotation );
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

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view ) => View?.Place( camera, view );
}

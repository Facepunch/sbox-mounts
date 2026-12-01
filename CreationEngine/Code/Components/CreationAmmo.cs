namespace CreationEngine;

/// <summary>
/// What something that's shot is like, in the engine's units.
/// </summary>
public sealed class ProjectileInfo
{
	/// <summary>The model that flies, or null if it's not seen.</summary>
	public Model Model { get; set; }

	/// <summary>The model that's left in what it hits, or null if nothing is.</summary>
	public Model StuckModel { get; set; }

	public float Speed { get; set; }

	/// <summary>How fast it falls, in inches a second squared.</summary>
	public float Gravity { get; set; }

	public float Range { get; set; }

	/// <summary>Whether it's there at once, and all the way from where it came from.</summary>
	public bool IsBeam { get; set; }

	/// <summary>What color a beam is, or the light that it gives off.</summary>
	public Color Color { get; set; } = Color.White;

	/// <summary>How far it gives off light, or zero if it doesn't.</summary>
	public float LightRadius { get; set; }

	/// <summary>How far it reaches from where it hits, or zero if it doesn't.</summary>
	public float ExplosionRadius { get; set; }

	/// <summary>How much that hurts those who weren't hit.</summary>
	public float ExplosionDamage { get; set; }

	public SoundEvent FlySound { get; set; }
	public SoundEvent ExplosionSound { get; set; }
}

/// <summary>
/// Arrows or bolts, which are all of a kind.
/// </summary>
public sealed class CreationAmmo : BaseAmmoResource
{
	public ProjectileInfo Projectile { get; set; }

	/// <summary>How much it adds to the damage of what shoots it.</summary>
	public float Damage { get; set; }

	/// <summary>The model of one that's about to be shot.</summary>
	public Model HeldModel { get; set; }

	/// <summary>The model of what actors carry them in.</summary>
	public Model QuiverModel { get; set; }
}

/// <summary>
/// Arrows or bolts that lie in the world. Games that pick things up by touch may only do so with weapons.
/// </summary>
[Title( "Creation Engine Ammo" )]
[Category( "Creation Engine" )]
public sealed class CreationAmmoPickup : BaseAmmoPickup, Component.ITriggerListener
{
	const float TouchDistance = 12;

	/// <summary>Add what's touched.</summary>
	internal void AddTrigger( Model model )
	{
		var trigger = AddComponent<BoxCollider>();
		trigger.IsTrigger = true;
		trigger.Center = model.Bounds.Center;
		trigger.Scale = model.Bounds.Size + TouchDistance * 2;
	}

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed )
			return;

		var inventory = other.GetComponentInParent<PlayerController>()?.GameObject.GetComponentInChildren<BaseInventoryComponent>();
		if ( inventory?.PickupMode == BaseInventoryComponent.PickupBehaviour.Touch && CanPickup( inventory ) )
			inventory.Add( this );
	}
}

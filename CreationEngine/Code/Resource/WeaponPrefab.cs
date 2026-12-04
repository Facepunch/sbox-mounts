namespace CreationEngine;

/// <summary>
/// What a weapon is like, in the game's units. Models and sounds are paths in the mount, and null if there's none.
/// </summary>
public sealed record WeaponDescription
{
	public string Name { get; init; }
	public int Value { get; init; }
	public float Damage { get; init; }

	/// <summary>How far it reaches from whoever swings it, or away from whoever shoots it.</summary>
	public float Reach { get; init; }

	/// <summary>How fast its attacks are.</summary>
	public float Speed { get; init; } = 1;
	public bool CanDrop { get; init; } = true;

	/// <summary>One of <see cref="WeaponHolds"/>.</summary>
	public string HoldType { get; init; }
	public bool IsTwoHanded { get; init; }

	public string DrawnModel { get; init; }
	public string SheathedModel { get; init; }
	public string HandBone { get; init; }
	public string SheathBone { get; init; }

	/// <summary>How it's turned in the fist of a body that it wasn't made for, from a blade that points out of it.</summary>
	public Rotation GripRotation { get; init; } = Rotation.Identity;

	/// <summary>The kind of weapon that bodies from elsewhere use it as, or null if they have animations of their own.</summary>
	public string BodyStyle { get; init; }

	// What's seen in first person.
	public string ArmsModel { get; init; }
	public string ViewModel { get; init; }

	/// <summary>The bone that the arms are seen from.</summary>
	public string ViewBone { get; init; }
	public string IdleClip { get; init; }
	public string DrawClip { get; init; }

	/// <summary>How it's swung, if it is.</summary>
	public IReadOnlyList<MeleeAttack> Attacks { get; init; } = [];
	public MeleeAttack PowerAttack { get; init; }

	/// <summary>How it's shot, or null if it isn't.</summary>
	public RangedDescription Ranged { get; init; }

	public string SwingSound { get; init; }
	public string DrawSound { get; init; }
	public string SheatheSound { get; init; }
	public IReadOnlyList<(string Surface, string Sound)> ImpactSounds { get; init; } = [];
}

/// <summary>
/// What something that's shot is like, in the game's units. Models and sounds are paths in the mount, and null if there's none.
/// </summary>
public sealed record ProjectileDescription
{
	public string Model { get; init; }
	public string StuckModel { get; init; }
	public float Speed { get; init; }

	/// <summary>How much of the world's gravity it feels.</summary>
	public float Gravity { get; init; }
	public float Range { get; init; }
	public bool IsBeam { get; init; }
	public Color Color { get; init; } = Color.White;
	public float LightRadius { get; init; }
	public float ExplosionRadius { get; init; }
	public float ExplosionDamage { get; init; }
	public string FlySound { get; init; }
	public string ExplosionSound { get; init; }
}

/// <summary>
/// How a weapon is shot, in the game's units.
/// </summary>
public sealed record RangedDescription
{
	public RangedAttack Attack { get; init; }

	/// <summary>Paths of all that it can shoot, from what it comes with. Empty if it needs nothing.</summary>
	public IReadOnlyList<string> Ammo { get; init; } = [];

	/// <summary>What it shoots if it needs nothing to.</summary>
	public ProjectileDescription Spell { get; init; }

	/// <summary>Whether it goes on for as long as it's held, and is as much for every second.</summary>
	public bool IsContinuous { get; init; }

	/// <summary>Whether it's stronger the longer it's drawn.</summary>
	public bool HasPower { get; init; }

	/// <summary>How far away actors shoot it from at most.</summary>
	public float ActorRange { get; init; }

	/// <summary>How far off actors can be, in degrees.</summary>
	public float ActorSpread { get; init; }

	// The models that move as it's drawn.
	public string RigModel { get; init; }
	public string ViewRigModel { get; init; }
	public string RigRest { get; init; }
	public string RigDraw { get; init; }
	public string RigHold { get; init; }
	public string RigRelease { get; init; }

	public string ArrowBone { get; init; }
	public string ViewArrowBone { get; init; }

	/// <summary>Where what's about to be shot is for those without such a bone, from the weapon.</summary>
	public Vector3 ArrowPosition { get; init; }
	public Rotation ArrowRotation { get; init; } = Rotation.Identity;

	/// <summary>Where a spell comes from, from the weapon.</summary>
	public Vector3 TipPosition { get; init; }

	public IReadOnlyList<(float Time, string Sound, bool IsCut)> DrawSounds { get; init; } = [];
	public IReadOnlyList<(float Time, string Sound, bool IsCut)> ReleaseSounds { get; init; } = [];
}

/// <summary>
/// Loads what prefabs and other resources are made out of, by its path in the mount.
/// </summary>
static class MountResources
{
	public static Model LoadMounted( this CreationMount host, string path ) => path is null ? null : Model.Load( $"mount://{host.Ident}/{path}.vmdl" );
	public static T LoadResource<T>( this CreationMount host, string path ) where T : GameResource => path is null ? null : GameResource.Load<T>( $"mount://{host.Ident}/{path}" );

	public static ProjectileInfo Build( this CreationMount host, ProjectileDescription projectile )
	{
		// What falls at the same rate as everything else in the game does, in meters.
		const float Gravity = 9.8f / 0.0254f;

		if ( projectile is null )
			return null;
		float scale = host.Units.Scale;
		return new ProjectileInfo
		{
			Model = host.LoadMounted( projectile.Model ),
			StuckModel = host.LoadMounted( projectile.StuckModel ),
			Speed = projectile.Speed * scale,
			Gravity = projectile.Gravity * Gravity,
			Range = projectile.Range * scale,
			IsBeam = projectile.IsBeam,
			Color = projectile.Color,
			LightRadius = projectile.LightRadius * scale,
			ExplosionRadius = projectile.ExplosionRadius * scale,
			ExplosionDamage = projectile.ExplosionDamage,
			FlySound = host.LoadResource<SoundEvent>( projectile.FlySound ),
			ExplosionSound = host.LoadResource<SoundEvent>( projectile.ExplosionSound ),
		};
	}
}

/// <summary>
/// Builds the prefab of something that lies in the world until it's picked up.
/// </summary>
public abstract class ItemPrefab : ResourceLoader<CreationMount>
{
	const float MinSize = 2;

	PrefabFile prefab;

	/// <summary>What it's called, and the path of its model in the mount.</summary>
	protected abstract (string Name, string Model) Describe();

	/// <summary>Add what it does.</summary>
	protected abstract void Build( GameObject root, Model model );

	protected override object Load()
	{
		var (name, modelPath) = Describe();
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", name )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", $"mount://{Host.Ident}/{modelPath}.vmdl" );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, name ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );
			var model = Host.LoadMounted( modelPath );
			AddBody( root, model );
			Build( root, model );
		}
		return prefab = builder.Create();
	}

	static void AddBody( GameObject root, Model model )
	{
		root.AddComponent<ModelRenderer>().Model = model;

		// Not all of them can be simulated as they are.
		if ( model?.Physics?.Parts.Count > 0 && !model.Physics.Parts.Any( x => x.Meshes.Count > 0 ) )
		{
			root.AddComponent<ModelCollider>().Model = model;
		}
		else if ( model is not null )
		{
			var box = root.AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = Vector3.Max( model.Bounds.Size, MinSize );
		}
		root.AddComponent<Rigidbody>();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}

/// <summary>
/// Builds the prefab of a weapon, to be picked up or carried by an actor.
/// </summary>
public abstract class WeaponPrefab : ItemPrefab
{
	const float DeployTime = 0.8f;

	/// <summary>How many arrows come with a bow.</summary>
	const int StartingAmmo = 50;

	WeaponDescription weapon;

	protected abstract WeaponDescription DescribeWeapon();

	protected override (string Name, string Model) Describe()
	{
		weapon = DescribeWeapon();
		return (weapon.Name, weapon.DrawnModel);
	}

	protected override void Build( GameObject root, Model model )
	{
		CreationWeapon component = weapon.Ranged is null ? AddMelee( root ) : AddRanged( root, weapon.Ranged );
		component.DisplayName = weapon.Name;
		component.Value = weapon.Value;
		component.PreferredSlot = weapon.Ranged is null ? 0 : 2;
		component.DeployTime = DeployTime;
		component.HoldType = weapon.HoldType;
		component.Handedness = weapon.IsTwoHanded ? BaseCombatWeapon.WeaponHandedness.Both : BaseCombatWeapon.WeaponHandedness.Right;
		component.CanDrop = weapon.CanDrop;

		component.DrawnModel = model;
		component.SheathedModel = LoadModel( weapon.SheathedModel );
		component.HandBone = weapon.HandBone;
		component.SheathBone = weapon.SheathBone;
		component.GripRotation = weapon.GripRotation;
		component.Mount = Host.Ident;
		component.BodyStyle = weapon.BodyStyle;
		component.ArmsModel = LoadModel( weapon.ArmsModel );
		component.ViewWeaponModel = LoadModel( weapon.ViewModel );
		component.ViewBone = weapon.ViewBone;
		component.IdleClip = weapon.IdleClip;
		component.DrawClip = weapon.DrawClip;

		component.AttackSound = LoadSound( weapon.SwingSound );
		component.DrawSound = LoadSound( weapon.DrawSound );
		component.SheatheSound = LoadSound( weapon.SheatheSound );
		component.ImpactSounds = weapon.ImpactSounds.Select( x => new ImpactSound { Surface = x.Surface, Sound = LoadSound( x.Sound ) } ).Where( x => x.Sound is not null ).ToList();
		weapon = null;
	}

	float Speed => weapon.Speed > 0 ? weapon.Speed : 1;

	CreationMeleeWeapon AddMelee( GameObject root )
	{
		var component = root.AddComponent<CreationMeleeWeapon>();
		component.Speed = Speed;
		component.Ballistics = component.Ballistics with { Damage = weapon.Damage, Range = weapon.Reach * Host.Units.Scale, Radius = 0 };
		component.Npc = component.Npc with { MinRange = 0, MaxRange = weapon.Reach * Host.Units.Scale, BurstMin = 1, BurstMax = 1 };
		component.PrimaryDelay = component.SecondaryDelay = 1 / component.Speed;
		component.Attacks = weapon.Attacks.ToList();
		component.PowerAttack = weapon.PowerAttack;
		return component;
	}

	CreationRangedWeapon AddRanged( GameObject root, RangedDescription ranged )
	{
		var component = root.AddComponent<CreationRangedWeapon>();
		component.Speed = Speed;
		component.Attack = ranged.Attack;
		component.IsContinuous = ranged.IsContinuous;
		component.HasPower = ranged.HasPower;
		component.Ballistics = component.Ballistics with
		{
			Damage = weapon.Damage, Range = weapon.Reach * Host.Units.Scale, Radius = 0,
			SpreadBase = ranged.ActorSpread, SpreadGrowth = 0
		};
		component.SetUpNpcUse( 0, ranged.ActorRange * Host.Units.Scale );
		component.PrimaryDelay = component.SecondaryDelay = 0;

		component.Ammo = ranged.Ammo.Select( Host.LoadResource<CreationAmmo> ).Where( x => x is not null ).ToList();
		component.UsesAmmo = component.Ammo.Count > 0;
		component.PrimaryAmmoType = component.Ammo.FirstOrDefault();
		component.StartingAmmo = component.UsesAmmo ? StartingAmmo : 0;
		component.Spell = Host.Build( ranged.Spell );

		component.RigModel = LoadModel( ranged.RigModel );
		component.ViewRigModel = LoadModel( ranged.ViewRigModel );
		component.RigRest = ranged.RigRest;
		component.RigDraw = ranged.RigDraw;
		component.RigHold = ranged.RigHold;
		component.RigRelease = ranged.RigRelease;
		component.ArrowBone = ranged.ArrowBone;
		component.ViewArrowBone = ranged.ViewArrowBone;
		component.ArrowPlace = new Transform( Host.Units.ToPosition( ranged.ArrowPosition ), ranged.ArrowRotation );
		component.TipPosition = Host.Units.ToPosition( ranged.TipPosition );
		component.DrawSounds = LoadSounds( ranged.DrawSounds );
		component.ReleaseSounds = LoadSounds( ranged.ReleaseSounds );
		return component;
	}

	List<TimedSound> LoadSounds( IEnumerable<(float Time, string Sound, bool IsCut)> sounds ) =>
		sounds.Select( x => new TimedSound { Time = x.Time, Sound = LoadSound( x.Sound ), IsCut = x.IsCut } ).Where( x => x.Sound is not null ).OrderBy( x => x.Time ).ToList();

	Model LoadModel( string path ) => Host.LoadMounted( path );
	SoundEvent LoadSound( string path ) => Host.LoadResource<SoundEvent>( path );
}

/// <summary>
/// Builds the prefab of arrows or bolts that can be picked up.
/// </summary>
/// <param name="name">What they're called.</param>
/// <param name="ammo">The path of what they are in the mount.</param>
/// <param name="model">The path of their model in the mount.</param>
public sealed class AmmoPrefab( string name, string ammo, string model ) : ItemPrefab
{
	/// <summary>How many there are, unless whatever places them says.</summary>
	const int Amount = 12;

	protected override (string Name, string Model) Describe() => (name, model);

	protected override void Build( GameObject root, Model model )
	{
		var pickup = root.AddComponent<CreationAmmoPickup>();
		if ( model is not null )
			pickup.AddTrigger( model );
		pickup.DisplayName = name;
		pickup.AmmoType = Host.LoadResource<CreationAmmo>( ammo );
		pickup.Amount = Amount;
	}
}

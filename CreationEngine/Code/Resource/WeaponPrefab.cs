namespace CreationEngine;

/// <summary>
/// What a weapon is like, in the game's units. Models and sounds are paths in the mount, and null if there's none.
/// </summary>
public sealed record WeaponDescription
{
	public string Name { get; init; }
	public int Value { get; init; }
	public float Damage { get; init; }

	/// <summary>How far it reaches from whoever swings it.</summary>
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

	// What's seen in first person.
	public string ArmsModel { get; init; }
	public string ViewModel { get; init; }

	/// <summary>Where the arms are seen from.</summary>
	public Vector3 ViewOrigin { get; init; }
	public string IdleClip { get; init; }
	public string DrawClip { get; init; }

	public IReadOnlyList<MeleeAttack> Attacks { get; init; } = [];
	public MeleeAttack PowerAttack { get; init; }

	public string SwingSound { get; init; }
	public string DrawSound { get; init; }
	public string SheatheSound { get; init; }
	public IReadOnlyList<(string Surface, string Sound)> ImpactSounds { get; init; } = [];
}

/// <summary>
/// Builds the prefab of a weapon, to be picked up or carried by an actor.
/// </summary>
public abstract class WeaponPrefab : ResourceLoader<CreationMount>
{
	const float DeployTime = 0.8f;
	const float MinSize = 2;

	PrefabFile prefab;

	protected abstract WeaponDescription Describe();

	protected override object Load()
	{
		var weapon = Describe();
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", weapon.Name )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", $"mount://{Host.Ident}/{weapon.DrawnModel}.vmdl" );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			Build( weapon, new GameObject( true, weapon.Name ) );
		}
		return prefab = builder.Create();
	}

	void Build( WeaponDescription weapon, GameObject root )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "removable" );

		var model = LoadModel( weapon.DrawnModel );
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

		var component = root.AddComponent<CreationWeapon>();
		component.DisplayName = weapon.Name;
		component.Value = weapon.Value;
		component.PreferredSlot = 0;
		component.DeployTime = DeployTime;
		component.HoldType = weapon.HoldType;
		component.Handedness = weapon.IsTwoHanded ? BaseCombatWeapon.WeaponHandedness.Both : BaseCombatWeapon.WeaponHandedness.Right;
		component.Ballistics = component.Ballistics with { Damage = weapon.Damage, Range = weapon.Reach * Host.Units.Scale, Radius = 0 };
		component.Npc = component.Npc with { MinRange = 0, MaxRange = weapon.Reach * Host.Units.Scale, BurstMin = 1, BurstMax = 1 };
		component.Speed = weapon.Speed > 0 ? weapon.Speed : 1;
		component.CanDrop = weapon.CanDrop;
		component.PrimaryDelay = component.SecondaryDelay = 1 / component.Speed;
		component.Attacks = weapon.Attacks.ToList();
		component.PowerAttack = weapon.PowerAttack;

		component.DrawnModel = model;
		component.SheathedModel = LoadModel( weapon.SheathedModel );
		component.HandBone = weapon.HandBone;
		component.SheathBone = weapon.SheathBone;
		component.ArmsModel = LoadModel( weapon.ArmsModel );
		component.ViewWeaponModel = LoadModel( weapon.ViewModel );
		component.ViewOrigin = Host.Units.ToPosition( weapon.ViewOrigin );
		component.IdleClip = weapon.IdleClip;
		component.DrawClip = weapon.DrawClip;

		component.AttackSound = LoadSound( weapon.SwingSound );
		component.DrawSound = LoadSound( weapon.DrawSound );
		component.SheatheSound = LoadSound( weapon.SheatheSound );
		component.ImpactSounds = weapon.ImpactSounds.Select( x => new ImpactSound { Surface = x.Surface, Sound = LoadSound( x.Sound ) } ).Where( x => x.Sound is not null ).ToList();
	}

	Model LoadModel( string path ) => path is null ? null : Model.Load( $"mount://{Host.Ident}/{path}.vmdl" );
	SoundEvent LoadSound( string path ) => path is null ? null : GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{path}" );

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}

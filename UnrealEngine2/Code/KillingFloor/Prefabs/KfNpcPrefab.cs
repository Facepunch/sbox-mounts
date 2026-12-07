using Sandbox;
using Sandbox.Npcs;
using Sandbox.Mounting;
using Sandbox.Npcs.Layers;
using UnrealEngine2.Base;
using UnrealEngine2.KillingFloor.Components;
using UnrealEngine2.KillingFloor.Npcs;

namespace UnrealEngine2.KillingFloor.Prefabs;

/// <summary>
/// Builds an NPC prefab the way the engine's NPC system expects (see the Sandbox game's <c>ExampleNpc</c> and the GoldSrc
/// mount's <c>NpcPrefabLoader</c>): an animated <see cref="SkinnedModelRenderer"/> with hitboxes, a hull collider, a
/// locked rigidbody, a <see cref="NavMeshAgent"/> and the navigation, senses, speech and animation layers.
/// </summary>
internal sealed class KfNpcPrefab( string title, string modelPath, (string Ref, string Type)[] skins, string graphPath, float health, float speed ) : ResourceLoader<GameMount>
{
	public ZedInfo Zed { get; init; }
	/// <summary>Survivors only: the KF weapon prefab they start with (<c>entities/weapons/&lt;Class&gt;.prefab</c>).</summary>
	public string Weapon { get; init; }
	public string RangedProjectile { get; init; }
	/// <summary>KF's DrawScale: Zeds are drawn larger than their raw meshes.</summary>
	public float DrawScale { get; init; } = 1;
	/// <summary>
	/// KF's collision cylinder, in Unreal units: half-height and radius. A KF pawn's mesh origin is the cylinder's
	/// centre (plus <see cref="PivotZ"/>), so the mesh stands <c>CollisionHeight</c> above the floor. KFHumanPawn's
	/// are 50 and 26.
	/// </summary>
	public float CollisionHeight { get; init; } = 50;
	public float CollisionRadius { get; init; } = 26;
	public float PivotZ { get; init; }
	/// <summary>Zeds only: the KF burning effect prefab (KFMonsterFlame).</summary>
	public string BurnEffect { get; init; }
	/// <summary>Relative path of the KF effect prefab played where a Zed dies (the Bloat's BileExplosion).</summary>
	public string DeathEffect { get; init; }

	protected override object Load()
	{
		var url = Host.Url( modelPath );
		var model = Model.Load( url );
		if ( model is not { IsError: false } ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", url );
		float scale = DrawScale > 0 ? DrawScale : 1;
		float height = Units.Inches( CollisionHeight * 2 );
		float radius = Units.Inches( CollisionRadius );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			root.AddComponent<KfStockMaterials>();
			root.Tags.Add( "npc" );

			var visuals = new GameObject( root, true, "model" );
			// Stand the mesh where KF does: its origin at the collision cylinder's centre, which is on the floor plus
			// CollisionHeight. KF's meshes still reach a few units below the cylinder (about 4 inches), which sank their
			// feet into the floor and, because the spawn menu stands a prefab on its preview model's bounds, spawned
			// them that far up in the air; so lift the mesh until its bounds sit on the floor.
			float standZ = Units.Inches( CollisionHeight + PivotZ );
			standZ = System.MathF.Max( standZ, -model.Bounds.Mins.z * scale );
			visuals.LocalPosition = Vector3.Up * standZ;
			visuals.LocalScale = scale;
			// The model is set when the NPC spawns (KfNpcAnimator.ModelPath), not here, as the GoldSrc mount's
			// alignModelToFloor NPCs do. The spawn menu measures a prefab whose renderer is empty with its preview model at
			// that renderer's offset and scale, so it stands on its feet; with the model already set, it measured the raw
			// mesh at the root instead and spawned NPCs half their height up in the air.
			var renderer = visuals.AddComponent<SkinnedModelRenderer>();
			ModelSkins.Apply( renderer, Host.Ident, Host.ResolveMaterials( skins ), Host.ModelMaterial, model );
			renderer.UseAnimGraph = true;
			// Bone objects let the engine attach a held weapon to KF's WeaponR_Bone.
			renderer.CreateBoneObjects = Zed is null;
			// Plays the sounds KF's animations carry: footsteps, bites, the Siren's scream, the Fleshpound's swings.
			visuals.AddComponent<AnimationSounds>();
			var hitboxes = visuals.AddComponent<ModelHitboxes>();
			hitboxes.Renderer = renderer;
			hitboxes.Target = root;

			var hull = new GameObject( root, true, "collider" );
			hull.Tags.Add( "playercontroller" );
			var collider = hull.AddComponent<BoxCollider>();
			collider.Center = Vector3.Up * (height * 0.5f);
			collider.Scale = new Vector3( radius * 2, radius * 2, height );
			// As the engine's own NPCs (the Sandbox scientist): awake from the start, so the agent moves it at once.
			var body = root.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.StartAsleep = false;
			body.MassOverride = 90;
			body.LinearDamping = 0.5f;
			body.AngularDamping = 2;
			body.EnableImpactDamage = false;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			agent.Acceleration = 2000;
			var navigation = root.AddComponent<NavigationLayer>();
			navigation.WalkSpeed = speed;
			navigation.RunSpeed = speed;
			var senses = root.AddComponent<SensesLayer>();
			senses.SightRange = Units.Inches( 3300 );
			senses.HearingRange = Units.Inches( 1700 );
			root.AddComponent<SpeechLayer>();
			var animation = root.AddComponent<AnimationLayer>();
			animation.EnableFootstepSounds = false;

			var animator = root.AddComponent<KfNpcAnimator>();
			animator.AnimationGraph = Host.Url( graphPath );
			animator.ModelPath = url;

			BaseNpc npc;
			if ( Zed is { } zed )
			{
				var kz = root.AddComponent<KfZed>();
				kz.ClassName = zed.ClassName;
				kz.Special = zed.Special;
				foreach ( var (trigger, clip) in zed.Animations.Specials )
					if ( Host.SequenceLength( url, clip ) is > 0 and var length ) kz.GestureLengths[trigger] = length;
				kz.MeleeDamage = zed.MeleeDamage;
				kz.StunsRemaining = zed.StunsRemaining;
				kz.StunTime = zed.StunTime;
				kz.MovingAttackChance = zed.MovingAttackChance;
				kz.DeathEffect = Host.Url( DeathEffect );
				if ( BurnEffect is not null ) kz.BurnEffect = GameObject.GetPrefab( Host.Url( BurnEffect ) );
				kz.MeleeRange = System.MathF.Max( zed.MeleeRange * Units.InchesPerUnit, radius + 20 );
				kz.MoanSound = KfSound.Get( Host, zed.MoanSound );
				kz.MeleeHitSound = KfSound.Get( Host, zed.MeleeHitSound );
				kz.ChallengeSound = KfSound.Get( Host, zed.ChallengeSound );
				animator.PainSound = KfSound.Get( Host, zed.PainSound );
				animator.DeathSound = KfSound.Get( Host, zed.DeathSound );
				if ( RangedProjectile is not null ) kz.RangedProjectile = GameObject.GetPrefab( Host.Url( RangedProjectile ) );
				npc = kz;
			}
			else
			{
				var survivor = root.AddComponent<KfSurvivor>();
				// The engine arms it from this list when it spawns; edit the list on the prefab to change the gun.
				if ( Weapon is not null && GameObject.GetPrefab( Host.Url( Weapon ) ) is { } gun ) survivor.WeaponChoices = [gun];
				survivor.IdleBehaviour = BaseCombatNpc.IdleBehaviours.Patrol;
				navigation.WalkSpeed = Units.Inches( 117 );
				npc = survivor;
			}

			npc.DisplayName = title;
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.Health = health;
			npc.MaxHealth = health;
			npc.EyeHeight = height * 0.9f;
		}
		return builder.Create();
	}
}

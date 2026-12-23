using Marathon.Game;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Marathon;

/// <summary>Builds the spawnable prefab for one enemy: body, gun, senses, movement and brain.</summary>
internal sealed class EnemyPrefabLoader( EnemyKind kind ) : ResourceLoader<MarathonMount>
{
	const float Metre = 39.37f;

	protected override object Load()
	{
		var model = Model.Load( kind.ModelPath );
		var rig = Host.EnemyRig( kind );
		if ( model is null || model.IsError || rig is null )
		{
			Log.Warning( $"Marathon: {Path}: its model or rig didn't load" );
			return null;
		}

		var builder = new Sandbox.Mounting.PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", kind.Name )
			.WithMetadata( "PreviewModel", kind.ModelPath )
			.WithMetadata( "Group", kind.Group );

		using ( builder.Scope() )
		{
			var root = new GameObject( true, kind.Name );
			root.Tags.Add( "npc" );

			// Sized from the skeleton: armour and capes stick out further than the body does.
			float tall = MathF.Max( Highest( rig ), 0.5f ) * Metre * kind.Size, wide = Width;

			var agent = root.Components.Create<NavMeshAgent>();
			agent.Height = tall;
			agent.Radius = wide;
			agent.MaxSpeed = 200;
			agent.Acceleration = 900;
			agent.UpdateRotation = false;
			agent.Separation = 0.4f;

			var body = new GameObject( root, true, "body" );
			body.LocalScale = kind.Size;
			body.LocalPosition = Vector3.Up * kind.Hover * Metre;
			var renderer = body.Components.Create<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;

			var animator = body.Components.Create<EnemyAnimator>();
			animator.Kind = kind.Id;
			animator.Renderer = renderer;

			var enemy = root.Components.Create<MarathonEnemy>();
			enemy.Kind = kind.Id;
			enemy.Body = animator;
			enemy.Renderer = renderer;
			enemy.DisplayName = kind.Name;
			enemy.Health = kind.Health;
			enemy.MaxHealth = kind.Health;
			enemy.EyeHeight = tall * (kind.Role == EnemyRole.Turret ? 0.5f : 0.92f) + kind.Hover * Metre;
			enemy.Faction = kind.Role == EnemyRole.Runner ? RunnerCatalog.Faction : kind.Group.Contains( "UESC" ) ? Factions.Enemy : Factions.Monster;

			if ( kind.Role != EnemyRole.Turret && Host.GunLoader( kind.Weapon )?.AddGun( body ) is { } gun )
			{
				animator.Gun = gun;
				enemy.GunModel = gun.Components.Get<BaseWeaponModel>();
			}

			var senses = root.Components.Create<SensesLayer>();
			senses.SightRange = (kind.Role is EnemyRole.Scout ? 110 : kind.Role is EnemyRole.Tick ? 18 : 60) * Metre;
			senses.HearingRange = 45 * Metre;
			// A turret can't walk round to look behind it, so it sees all the way round.
			senses.FieldOfView = kind.Role is EnemyRole.Turret ? 360 : kind.Role is EnemyRole.Tick or EnemyRole.Husk ? 300 : 160;
			senses.Targets = SensesLayer.SenseTargets.Players | SensesLayer.SenseTargets.Npcs;

			var move = root.Components.Create<NavigationLayer>();
			move.WalkSpeed = 80;
			move.RunSpeed = 200;
			move.TurnSpeed = 5;

			var physics = root.Components.Create<Rigidbody>();
			physics.MotionEnabled = false;
			physics.MassOverride = 120;
			physics.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var solid = new GameObject( root, true, "collider" );
			solid.Tags.Add( "playercontroller" );
			var box = solid.Components.Create<BoxCollider>();
			// The turret's leg is as solid as the rest of it.
			float height = kind.Role == EnemyRole.Turret ? tall + kind.Hover * Metre : tall;
			box.Center = new Vector3( 0, 0, height / 2 );
			box.Scale = new Vector3( wide * 2, wide * 2, height );

			// What bullets hit: the head counts double, as a headshot.
			enemy.HeadBox = Hitbox( root, "head", root, rig.Head, 0.15f, 0.05f, "head" );
			enemy.ChestBox = Hitbox( root, "chest", root, rig.Chest, MathF.Max( 0.24f, wide / Metre / kind.Size * 0.9f ), -0.35f, "chest" );
			var legs = new GameObject( root, true, "legs" ).Components.Create<ManualHitbox>();
			legs.Target = root;
			legs.Shape = ManualHitbox.HitboxShape.Capsule;
			legs.Radius = wide * 0.75f;
			bool limbs = rig.Chest >= 0; // the rest are one lump
			legs.CenterA = Vector3.Up * (kind.Hover * Metre + wide * 0.75f);
			legs.CenterB = Vector3.Up * (kind.Hover * Metre + MathF.Max( tall * (limbs ? 0.5f : 0.9f) - (limbs ? 0 : wide * 0.75f), wide * 0.75f ));
			legs.HitboxTags = new TagSet { limbs ? "leg" : "chest" };

			if ( kind.Barrier > 0 )
			{
				var (sheet, weak) = EnemyShield.Boxes( Host, rig.Skeleton );
				var barrier = enemy.BarrierBox = new GameObject( root, true, "barrier" );
				Pane( sheet, MarathonEnemy.BarrierTag );
				Pane( weak, MarathonEnemy.WeakPointTag );

				void Pane( BBox box, string tag )
				{
					var pane = barrier.Components.Create<ManualHitbox>();
					pane.Target = root;
					pane.Shape = ManualHitbox.HitboxShape.Box;
					(pane.CenterA, pane.CenterB) = (box.Center, box.Size); // for a box, these are its middle and its size
					pane.HitboxTags = new TagSet { tag };
				}
			}

			GameObject Hitbox( GameObject parent, string name, GameObject target, int bone, float radius, float down, string tag )
			{
				if ( bone < 0 ) return null;
				var go = new GameObject( parent, true, name );
				go.LocalPosition = rig.Skeleton.ModelPosition[bone] * Metre * kind.Size;
				var hit = go.Components.Create<ManualHitbox>();
				hit.Target = target;
				hit.Shape = ManualHitbox.HitboxShape.Capsule;
				hit.Radius = radius * Metre * kind.Size;
				hit.CenterA = Vector3.Up * 0.08f * Metre * kind.Size;
				hit.CenterB = Vector3.Up * down * Metre * kind.Size;
				hit.HitboxTags = new TagSet { tag };
				return go;
			}
		}

		var prefab = builder.Create();
		Host.TrackPrefab( prefab );
		return prefab;
	}

	float Width => kind.Role switch
	{
		EnemyRole.Queen => 60,
		EnemyRole.Praetorian => 34,
		EnemyRole.Compiler => 26,
		EnemyRole.Tick => 12,
		EnemyRole.Drone or EnemyRole.Turret => 18,
		_ => 16 * kind.Size,
	};

	static float Highest( Formats.EnemyRig rig )
	{
		int top = rig.Head >= 0 ? rig.Head : rig.Chest;
		return top >= 0 ? rig.Skeleton.ModelPosition[top].z + 0.18f : rig.Skeleton.ModelPosition.Max( x => x.z );
	}
}

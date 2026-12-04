using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Diesel;

sealed class PaydayNpcPrefabLoader( NpcDefinition definition ) : ResourceLoader<PaydayMount>
{
	PrefabFile prefab;
	protected override async Task<object> LoadAsync()
	{
		var model = await ResourceLibrary.LoadAsync<Model>( $"mount://payday/{definition.Model}.vmdl" );
		if ( model is null || model.IsError ) throw new InvalidDataException( $"Missing skeletal model for {definition.Id}." );
		var preview = await ResourceLibrary.LoadAsync<Model>( $"mount://payday/{definition.Model}.vmdl/reference.vmdl" );
		GameObject weapon = null;
		Model shieldModel = null;
		SoundEvent visorSound = null;
		SoundEvent chargeSound = null, holdSound = null;
		async Task<SoundEvent> Voice( string suffix )
		{
			var path = Host.SoundPath( definition.VoicePrefix + suffix );
			return path is null ? null : await ResourceLibrary.LoadAsync<SoundEvent>( path );
		}
		var contact = await Voice( "_c01x_plu" );
		var pain = await Voice( "_x01a_any_3p" );
		var death = await Voice( "_x02a_any_3p" );
		var panic = definition.Civilian ? await Voice( "_a01x_any" ) : null;
		if ( definition.Id == "taser" )
		{
			chargeSound = await ResourceLibrary.LoadAsync<SoundEvent>( Host.SoundPath( "taser_charge" ) );
			holdSound = await ResourceLibrary.LoadAsync<SoundEvent>( Host.SoundPath( "tasered_loop" ) );
		}
		if ( definition.Id == "bulldozer" && Host.SoundPath( "bulldozer_visor_shatter" ) is { } soundPath )
			visorSound = await ResourceLibrary.LoadAsync<SoundEvent>( soundPath );
		if ( definition.Id == "shield" )
			shieldModel = await ResourceLibrary.LoadAsync<Model>( "mount://payday/units/weapons/shield/shield.unit.vmdl" );
		if ( definition.Weapon is { } id )
		{
			string path = $"mount://payday/{WeaponDefinition.Get( id ).Root}";
			await ResourceLibrary.LoadAsync<PrefabFile>( path );
			weapon = GameObject.GetPrefab( path );
		}
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", definition.Title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", $"mount://payday/{definition.Model}.vmdl/reference.vmdl" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, definition.Title );
			root.Tags.Add( "npc" );
			var voice = root.AddComponent<PaydayNpcVoice>();
			voice.ContactSound = contact; voice.PainSound = pain; voice.DeathSound = death; voice.PanicSound = panic;
			var renderer = new GameObject( true, "Character" ) { Parent = root }.AddComponent<SkinnedModelRenderer>();
			renderer.Model = preview; renderer.UseAnimGraph = false; renderer.CreateBoneObjects = true;
			root.AddComponent<ModelHitboxes>().Renderer = renderer;
			BaseNpc npc;
			if ( definition.Civilian ) npc = root.AddComponent<PaydayCivilian>();
			else
			{
				PaydayCombatNpc combat = definition.Id switch
				{
					"bulldozer" => root.AddComponent<PaydayBulldozer>(),
					"taser" or "cloaker" => root.AddComponent<PaydayDisablerNpc>(),
					_ => root.AddComponent<PaydayCombatNpc>()
				};
				if ( combat is PaydayBulldozer bulldozer ) bulldozer.VisorBreakSound = visorSound;
				if ( combat is PaydayDisablerNpc disabler )
				{
					disabler.AttackKind = definition.Id == "taser" ? PaydayDisablerNpc.AttackKinds.Taser : PaydayDisablerNpc.AttackKinds.Cloaker;
					disabler.AttackRange = (definition.Id == "taser" ? 1400 : 1500) / 2.54f;
					disabler.ChargeSound = chargeSound; disabler.HoldSound = holdSound;
					if ( definition.Id == "cloaker" )
					{
						var kick = Host.Characters[definition.Id].Clips["special"];
						disabler.SpecialAnimationDuration = kick.Duration;
						// This authored action marker is the strike point in the imported kick.
						disabler.Windup = kick.Cues.First( cue => cue.Name == "anim_act_01" ).Time;
					}
				}
				combat.Faction = definition.Faction;
				combat.InitiallyHostile = definition.HostileToPlayer;
				combat.RescueCivilians = definition.Faction == Factions.Ally;
				if ( definition.Id is "shield" or "bulldozer" or "taser" or "cloaker" ) combat.RescueCivilians = false;
				if ( shieldModel is not null )
				{
					var shield = new GameObject( true, "Ballistic shield" ) { Parent = root };
					shield.AddComponent<ModelRenderer>().Model = shieldModel;
					var collision = shield.AddComponent<ModelCollider>();
					collision.Model = shieldModel; collision.Static = false;
					shield.AddComponent<Rigidbody>().MotionEnabled = false;
					combat.BallisticShield = shield.AddComponent<PaydayShield>();
					combat.BallisticShield.Carrier = renderer;
				}
				combat.WeaponChoices = [weapon];
				combat.IdleBehaviour = BaseCombatNpc.IdleBehaviours.HoldPost;
				npc = combat;
			}
			npc.Renderer = renderer; npc.DisplayName = definition.Title; npc.Health = definition.Health; npc.MaxHealth = definition.Health;
			root.AddComponent<AnimationLayer>();
			var senses = root.AddComponent<SensesLayer>(); senses.SightRange = 1600; senses.HearingRange = 1200; senses.FieldOfView = 140;
			root.AddComponent<PaydayDoorNavigation>();
			var agent = root.AddComponent<NavMeshAgent>(); agent.Radius = 12; agent.Height = 70;
			var capsule = root.AddComponent<CapsuleCollider>(); capsule.Radius = 12; capsule.Start = new Vector3( 0, 0, 12 ); capsule.End = new Vector3( 0, 0, 58 );
			var body = root.AddComponent<Rigidbody>(); body.MotionEnabled = false;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };
			body.AngularDamping = 2;
			var animation = root.AddComponent<PaydayNpcAnimator>(); animation.CharacterId = definition.Id; animation.Renderer = renderer;
			animation.Model = model;
		}
		return prefab = builder.Create();
	}
	protected override void Shutdown() { PrefabBuilder.Destroy( prefab ); prefab = null; base.Shutdown(); }
}

sealed class PaydayAlarmPrefabLoader : ResourceLoader<PaydayMount>
{
	PrefabFile prefab;
	const string Unit = "units/world/props/office/desk_accessories/desk_phone_02";
	protected override async Task<object> LoadAsync()
	{
		var model = await ResourceLibrary.LoadAsync<Model>( $"mount://payday/{Unit}.unit.vmdl" );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Alarm phone" ).WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", $"mount://payday/{Unit}.unit.vmdl" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Alarm phone" );
			root.AddComponent<ModelRenderer>().Model = model;
			var collider = root.AddComponent<BoxCollider>(); collider.Center = model.Bounds.Center; collider.Scale = model.Bounds.Size;
			var alarm = root.AddComponent<PaydayAlarm>();
			var lamp = new GameObject( false, "Alarm indicator" ) { Parent = root };
			lamp.LocalPosition = model.Bounds.Center + Vector3.Up * 5;
			alarm.Indicator = lamp.AddComponent<PointLight>();
			alarm.Indicator.LightColor = Color.Red * 3;
			alarm.Indicator.Radius = 80;
			alarm.Indicator.Enabled = false; lamp.Enabled = true;
		}
		return prefab = builder.Create();
	}
	protected override void Shutdown() { PrefabBuilder.Destroy( prefab ); prefab = null; base.Shutdown(); }
}

using System;
using Sandbox.Npcs.Layers;
using SithEngine.Sith;

namespace SithEngine;

public sealed record SithNpcDef(
	string Id,
	string Title,
	string Model3do,
	string Faction,
	string ActorTemplate = null,
	float WalkSpeed = 133f,
	float RunSpeed = 240f,
	float CapsuleRadius = 16f,
	float CapsuleHeight = 72f,
	float Health = 60f,
	SithAiArchetype Archetype = SithAiArchetype.Ranged,
	string AiFile = null,
	string PuppetFile = null,
	string SoundClass = null,
	string CogProfile = null,
	bool HostileToPlayers = true,
	bool IsFlying = false,
	float HoverHeight = 64f,
	bool IsImmobile = false,
	bool IsSwimmer = false );

public sealed class SithNpcPrefabLoader( SithNpcDef def ) : ResourceLoader<SithMount>
{
	public static IReadOnlyList<SithNpcDef> DefaultRoster =>
	[
		// Milestone 1 Focus: Stormtrooper & Imperial Officer (driven from retail static.jkl templates)
		new( "stormtrooper", "Stormtrooper", "st.3do", "sith_imperial", "stormtroop", 133f, 267f, 16f, 72f, 60f, SithAiArchetype.Ranged, "stdefault.ai", "st.pup", "st.snd", "actor_st.cog" ),
		new( "imperial_officer", "Imperial Officer", "io.3do", "sith_imperial", "iofficer", 120f, 240f, 16f, 72f, 30f, SithAiArchetype.Ranged, "iodefault.ai", "io.pup", "io.snd", "actor_io.cog" ),

		// Milestone 2: Elite Imperials & Heavy Troopers
		new( "imperial_commando", "Imperial Commando", "ic.3do", "sith_imperial", "icommando", 147f, 293f, 16f, 72f, 90f, SithAiArchetype.Ranged, "icdefault.ai", "ic.pup", "ic.snd", "actor_ic.cog" ),
		new( "imperial_commando_repeater", "Imperial Commando (Repeater)", "icrpt.3do", "sith_imperial", "icommandorpt", 147f, 293f, 16f, 72f, 90f, SithAiArchetype.Ranged, "icreapdefault.ai", "ic.pup", "icrpt.snd", "actor_i2.cog" ),
		new( "fieldtrooper", "Fieldtrooper", "s2.3do", "sith_imperial", "stormtroop2", 120f, 240f, 16f, 72f, 70f, SithAiArchetype.Ranged, "stdefault.ai", "st.pup", "s2.snd", "actor_st.cog" ),
		new( "stormtrooper_repeater", "Stormtrooper (Repeater)", "s3.3do", "sith_imperial", "stormtroop3", 120f, 240f, 16f, 72f, 70f, SithAiArchetype.Ranged, "streapdefault.ai", "s3.pup", "s3.snd", "actor_s2.cog" ),
		new( "stormtrooper_rail", "Stormtrooper (Rail Detonator)", "s4.3do", "sith_imperial", "stormtroop4", 120f, 240f, 16f, 72f, 70f, SithAiArchetype.Ranged, "straildefault.ai", "s2.pup", "s4.snd", "actor_s3.cog" ),
		// Milestone 4: War Machines, Auto-Turrets & Flying Droids
		new( "atst", "AT-ST Walker", "at.3do", "sith_imperial", "atst", 100f, 160f, 42f, 180f, 400f, SithAiArchetype.Ranged, "atstdefault.ai", "atst.pup", "atst.snd", "actor_atst.cog" ),
		new( "box_turret", "Box Auto-Turret", "tur1.3do", "sith_imperial", "boxturret", 0f, 0f, 22f, 42f, 80f, SithAiArchetype.Ranged, "turbdefault.ai", "tur1.pup", "turret.snd", "class_boxturret.cog", IsImmobile: true ),
		new( "box_turret_heavy", "Heavy Box Auto-Turret", "tur4.3do", "sith_imperial", "boxturret4", 0f, 0f, 36f, 64f, 150f, SithAiArchetype.Ranged, "turbbdefault.ai", "tur1.pup", "turret.snd", "class_boxturret4.cog", IsImmobile: true ),
		new( "round_turret", "Round Auto-Turret", "tur2.3do", "sith_imperial", "roundturret", 0f, 0f, 24f, 46f, 100f, SithAiArchetype.Ranged, "turdefault.ai", "tur2.pup", "turret.snd", "class_roundturret.cog", IsImmobile: true ),
		new( "probe_droid", "Imperial Probe Droid", "pb.3do", "sith_imperial", "probedroid", 130f, 220f, 24f, 64f, 90f, SithAiArchetype.Ranged, "pddefault.ai", "pb.pup", "pb.snd", "actor_pd.cog", IsFlying: true, HoverHeight: 68f ),
		new( "training_remote", "Training Remote", "remo.3do", "sith_imperial", "remote", 150f, 260f, 12f, 24f, 30f, SithAiArchetype.Ranged, "redefault.ai", null, "re.snd", "actor_re.cog", IsFlying: true, HoverHeight: 54f ),
		new( "sentry_droid", "Sentry Droid", "rs.3do", "sith_imperial", "robotsentry", 140f, 240f, 18f, 44f, 60f, SithAiArchetype.Ranged, "sddefault.ai", null, "rs.snd", "actor_sd.cog", IsFlying: true, HoverHeight: 60f ),

		// Milestone 6 Dark Jedi (preserving retail HP & resistances, configurable via ClientEditable)
		new( "yun", "Yun", "yu.3do", "sith_darkjedi", "yun", 130f, 270f, 16f, 72f, 500f, SithAiArchetype.DarkJedi, "yun.ai", "yu.pup", "yu.snd" ),
		new( "boc", "Boc", "bo.3do", "sith_darkjedi", "boc", 135f, 285f, 16f, 72f, 1500f, SithAiArchetype.DarkJedi, "boc.ai", "bo.pup", "bo.snd" ),
		new( "maw", "Maw", "ma.3do", "sith_darkjedi", "maw", 130f, 260f, 18f, 64f, 900f, SithAiArchetype.DarkJedi, "maw.ai", "ma.pup", "ma.snd", IsFlying: true, HoverHeight: 54f ),
		new( "jerec", "Jerec", "je.3do", "sith_darkjedi", "jerec", 135f, 280f, 16f, 76f, 2000f, SithAiArchetype.DarkJedi, "jerec.ai", "je.pup", "je.snd" ),
		new( "gorc", "Gorc", "go.3do", "sith_darkjedi", "gorc", 120f, 240f, 24f, 110f, 800f, SithAiArchetype.DarkJedi, "gorc.ai", "go.pup", "go.snd" ),
		new( "pic", "Pic", "pi.3do", "sith_darkjedi", "pic", 135f, 265f, 14f, 52f, 600f, SithAiArchetype.DarkJedi, "pic.ai", "pi.pup", "pi.snd" ),
		new( "sariss", "Sariss", "sa.3do", "sith_darkjedi", "sariss", 130f, 270f, 16f, 72f, 1900f, SithAiArchetype.DarkJedi, "sariss.ai", "sa.pup", "sa.snd" ),

		// Milestone 3: Mercenaries, Bounty Hunters & Grenadiers
		new( "greedo", "Rodian (Greedo)", "gr.3do", "sith_mercenary", "greedo", 120f, 240f, 16f, 72f, 40f, SithAiArchetype.Ranged, "grdefault.ai", "gr.pup", "gr.snd", "actor_gr.cog" ),
		new( "ree_yees", "Gran Grenadier (Ree-Yees)", "rh.3do", "sith_mercenary", "reeyeesbh", 120f, 240f, 16f, 72f, 60f, SithAiArchetype.Ranged, "rytherdefault.ai", "ry.pup", "ry.snd", "actor_ry.cog" ),
		new( "ree_yees_gun", "Gran Rifleman", "rystr.3do", "sith_mercenary", "reeyeesgun", 120f, 240f, 16f, 72f, 50f, SithAiArchetype.Ranged, "rydefault.ai", "rystr.pup", "rystr.snd", "actor_rb.cog" ),
		new( "ree_yees_fist", "Gran Brawler", "ry.3do", "sith_mercenary", "reeyeesfist", 133f, 267f, 16f, 72f, 50f, SithAiArchetype.Melee, "rypundefault.ai", "ryfist.pup", "ryfist.snd", "actor_rf.cog" ),
		new( "tusken_raider", "Tusken Raider (Bowcaster)", "tk.3do", "sith_mercenary", "tuskan", 120f, 240f, 16f, 72f, 50f, SithAiArchetype.Ranged, "tuproddefault.ai", "tk.pup", "tk.snd", "actor_tk.cog" ),
		new( "tusken_raider_gun", "Tusken Raider (Rifle)", "tkstr.3do", "sith_mercenary", "tuskangun", 120f, 240f, 16f, 72f, 50f, SithAiArchetype.Ranged, "tudefault.ai", "tkstr.pup", "tkstr.snd", "actor_tb.cog" ),
		new( "bossk", "Trandoshan (Bossk)", "bs.3do", "sith_mercenary", "bossk", 120f, 240f, 18f, 76f, 120f, SithAiArchetype.Ranged, "bodefault.ai", "bs.pup", "bs.snd", "actor_bs.cog" ),
		new( "bossk_rail", "Trandoshan (Rail Detonator)", "bsrld.3do", "sith_mercenary", "bosskrld", 120f, 240f, 18f, 76f, 120f, SithAiArchetype.Ranged, "bldefault.ai", "bs.pup", "bsrld.snd", "actor_s3.cog" ),
		new( "gamorrean", "Gamorrean Guard", "gm.3do", "sith_mercenary", "gammorean", 110f, 220f, 20f, 76f, 120f, SithAiArchetype.Melee, "ggdefault.ai", "gm.pup", "gm.snd", "actor_gg.cog" ),

		// Rebels & Neutrals
		new( "kyle_katarn", "Kyle Katarn", "ky.3do", "sith_rebel", null, 133f, 260f, 16f, 72f, 150f, SithAiArchetype.Ranged, "stdefault.ai", "ky.pup", "ky.snd", null, HostileToPlayers: false ),
		new( "8t88", "8t88", "8t.3do", "sith_neutral", "8t88", 110f, 200f, 16f, 76f, 120f, SithAiArchetype.Passive, "noweapon.ai", "8t.pup", "8t.snd", null, HostileToPlayers: false ),

		// Milestone 5: Civilians, Utility Droids & Creatures
		new( "civilian_man1", "Civilian (Man 1)", "mn.3do", "sith_neutral", "man1", 75f, 160f, 15f, 72f, 50f, SithAiArchetype.Passive, "peddefault.ai", "mn.pup", "mn1.snd", "actor_pm.cog", HostileToPlayers: false ),
		new( "civilian_man2", "Civilian (Man 2)", "m2.3do", "sith_neutral", "man2", 75f, 160f, 15f, 72f, 50f, SithAiArchetype.Passive, "peddefault.ai", "m2.pup", "mn1.snd", "actor_pm.cog", HostileToPlayers: false ),
		new( "civilian_woman1", "Civilian (Woman 1)", "wm.3do", "sith_neutral", "woman1", 75f, 160f, 14f, 68f, 50f, SithAiArchetype.Passive, "peddefault.ai", "wm.pup", "wm1.snd", "actor_pf.cog", HostileToPlayers: false ),
		new( "civilian_woman2", "Civilian (Woman 2)", "w2.3do", "sith_neutral", "woman2", 75f, 160f, 14f, 68f, 50f, SithAiArchetype.Passive, "peddefault.ai", "w2.pup", "wm1.snd", "actor_pf.cog", HostileToPlayers: false ),
		new( "ugnaught", "Ugnaught", "ugalt.3do", "sith_neutral", "ug", 75f, 150f, 14f, 52f, 30f, SithAiArchetype.Passive, "peddefault.ai", "ug.pup", "ug.snd", "actor_ug.cog", HostileToPlayers: false ),
		new( "gonk_droid", "GNK Power Droid (Gonk)", "pd.3do", "sith_neutral", "powerdroid", 35f, 70f, 18f, 56f, 50f, SithAiArchetype.Passive, "gonk.ai", "pd.pup", "gonk.snd", "actor_go.cog", HostileToPlayers: false ),
		new( "r2_droid", "R2 Astromech Droid", "r2.3do", "sith_neutral", "r2", 65f, 130f, 16f, 48f, 50f, SithAiArchetype.Passive, "drdefault.ai", "r2.pup", "r2.snd", "actor_r2.cog", HostileToPlayers: false ),
		new( "r5_droid", "R5 Astromech Droid", "r5.3do", "sith_neutral", "r5", 65f, 130f, 16f, 48f, 50f, SithAiArchetype.Passive, "drdefault.ai", "r5.pup", "r2.snd", "actor_r5.cog", HostileToPlayers: false ),
		new( "mouse_droid", "MSE-6 Mouse Droid", "mb.3do", "sith_neutral", "mousebot", 135f, 260f, 12f, 22f, 10f, SithAiArchetype.Passive, "mouse.ai", null, "mousebot.snd", "actor_mb.cog", HostileToPlayers: false ),
		new( "protocol_droid", "Protocol Droid (C-3PO)", "c3.3do", "sith_neutral", "seethreepio", 55f, 110f, 16f, 72f, 50f, SithAiArchetype.Passive, "drdefault.ai", "c3.pup", "c3po.snd", "actor_c3po.cog", HostileToPlayers: false ),
		new( "kell_dragon", "Kell Dragon", "kd.3do", "sith_mercenary", "kelldragon", 145f, 280f, 28f, 84f, 500f, SithAiArchetype.Melee, "kddefault.ai", "kd.pup", "kd.snd", "actor_kd.cog" ),
		new( "mynock", "Mynock", "my.3do", "sith_mercenary", "mynok", 145f, 260f, 20f, 40f, 40f, SithAiArchetype.Melee, "maidefault.ai", "my.pup", "mynoc.snd", "actor_mailoc.cog", IsFlying: true, HoverHeight: 72f ),
		new( "water_sucker", "Drugon (Water Sucker)", "su.3do", "sith_mercenary", "sucker", 120f, 220f, 34f, 68f, 160f, SithAiArchetype.Melee, "dudefault.ai", "su.pup", "sucker.snd", null, IsFlying: true, HoverHeight: 0f, IsSwimmer: true ),
		new( "water_octopus", "Water Cyclops (Octopus)", "oc.3do", "sith_mercenary", "octopus", 100f, 190f, 28f, 64f, 100f, SithAiArchetype.Melee, "wcdefault.ai", "oc.pup", null, null, IsFlying: true, HoverHeight: 0f, IsSwimmer: true ),
	];

	private PrefabFile _prefab;

	protected override async Task<object> LoadAsync()
	{
		SithActorTemplate tpl = null;
		if ( !string.IsNullOrWhiteSpace( def.ActorTemplate ) )
			Host?.Templates?.TryGetActor( def.ActorTemplate, out tpl );

		string model3do = !string.IsNullOrWhiteSpace( def.Model3do ) ? def.Model3do : tpl?.Model3do;
		var modelUrl = Host?.FindModelUrl( model3do );
		if ( string.IsNullOrWhiteSpace( modelUrl ) )
			return null;

		var model = Model.Load( modelUrl );
		if ( model is null || model.IsError )
			return null;

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", def.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelUrl );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			BuildActorIntoGameObject( Host, go, def, tpl, model, startSleeping: false );
		}

		return _prefab = builder.Create();
	}

	internal static SithNpcDef FindRosterDefForTemplate( string templateName, string model3do )
	{
		if ( !string.IsNullOrWhiteSpace( templateName ) )
		{
			foreach ( var d in DefaultRoster )
			{
				if ( string.Equals( d.ActorTemplate, templateName, StringComparison.OrdinalIgnoreCase ) )
					return d;
			}
		}

		if ( !string.IsNullOrWhiteSpace( model3do ) )
		{
			foreach ( var d in DefaultRoster )
			{
				if ( string.Equals( d.Model3do, model3do, StringComparison.OrdinalIgnoreCase ) )
					return d;
			}
		}

		return null;
	}

	internal static SithNpc BuildActorIntoGameObject(
		SithMount host,
		GameObject go,
		SithNpcDef def,
		SithActorTemplate tpl,
		Model model,
		bool startSleeping )
	{
		go.Tags.Add( "npc" );

		string model3do = !string.IsNullOrWhiteSpace( def.Model3do ) ? def.Model3do : tpl?.Model3do;
		var visual = new GameObject( go, true, "Model" ) { LocalPosition = Vector3.Up * -model.Bounds.Mins.z };
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		renderer.CreateBoneObjects = true;

		var hull = new GameObject( go, true, "Collider" );
		hull.Tags.Add( "playercontroller" );
		var capsule = hull.AddComponent<CapsuleCollider>();
		capsule.Radius = def.CapsuleRadius;
		capsule.Start = Vector3.Up * def.CapsuleRadius;
		capsule.End = Vector3.Up * MathF.Max( def.CapsuleRadius * 2f, def.CapsuleHeight - def.CapsuleRadius );

		bool isImmobile = def.IsImmobile || tpl?.IsImmobile == true;
		bool isSwimmer = def.IsSwimmer;
		bool isFlying = !isImmobile && (def.IsFlying || isSwimmer || tpl?.IsFlying == true);

		var body = go.AddComponent<Rigidbody>();
		body.MotionEnabled = !isImmobile;
		body.Gravity = !isFlying && !isImmobile;
		body.EnableImpactDamage = false;
		body.CollisionEventsEnabled = true;
		body.Locking = new PhysicsLock { Pitch = true, Roll = true, Yaw = isImmobile };

		float scale = host?.UnitScale ?? 400f;
		float walkSpeed = tpl is not null ? Math.Clamp( tpl.SteadySpeedJku( 1.0f ) * scale, 26f, 240f ) : def.WalkSpeed;
		float runSpeed = tpl is not null ? Math.Clamp( tpl.SteadySpeedJku( 2.0f ) * scale, 52f, 360f ) : def.RunSpeed;

		if ( isFlying )
		{
			var flyer = go.AddComponent<FlyingLayer>();
			flyer.Bounds = isSwimmer ? FlyingLayer.FlyingBounds.WaterOnly : FlyingLayer.FlyingBounds.AirOnly;
			flyer.HoverHeight = isSwimmer ? 0f : def.HoverHeight;
			flyer.Acceleration = 380f;
			flyer.WalkSpeed = MathF.Max( 100f, walkSpeed );
			flyer.RunSpeed = MathF.Max( 180f, runSpeed );
		}
		else if ( !isImmobile )
		{
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = def.CapsuleRadius;
			agent.Height = def.CapsuleHeight;

			var navigation = go.AddComponent<NavigationLayer>();
			navigation.MovementMode = NavigationLayer.MovementModes.Physics;
			navigation.WalkSpeed = walkSpeed;
			navigation.RunSpeed = runSpeed;
		}

		var senses = go.AddComponent<SensesLayer>();

		var animation = go.AddComponent<AnimationLayer>();
		animation.EnableFootstepSounds = false;
		animation.TurnsBody = false;

		var npc = go.AddComponent<SithNpc>();
		npc.DisplayName = def.Title;
		npc.ActorTemplateName = !string.IsNullOrWhiteSpace( def.ActorTemplate ) ? def.ActorTemplate : tpl?.Name;
		npc.Model3doName = model3do;
		npc.PuppetFileName = !string.IsNullOrWhiteSpace( def.PuppetFile ) ? def.PuppetFile : tpl?.Puppet;
		npc.AiFileName = !string.IsNullOrWhiteSpace( def.AiFile ) ? def.AiFile : tpl?.AiClass;
		npc.SoundClassName = !string.IsNullOrWhiteSpace( def.SoundClass ) ? def.SoundClass : tpl?.SoundClass;
		npc.CogProfileName = !string.IsNullOrWhiteSpace( def.CogProfile ) ? def.CogProfile : tpl?.Cog;

		npc.NpcFaction = SithNpc.ParseFactionOption( def.Faction );
		npc.Faction = SithNpc.MapFactionToString( npc.NpcFaction );
		npc.HostileToPlayers = def.HostileToPlayers;

		float hp = tpl is { Health: > 0f } ? tpl.Health : def.Health;
		npc.Health = hp;
		npc.MaxHealth = hp;
		npc.EditableMaxHealth = hp;
		npc.AiArchetype = def.Archetype;
		npc.WalkSpeed = walkSpeed;
		npc.RunSpeed = runSpeed;
		npc.Renderer = renderer;
		npc.VisualObject = visual;
		npc.Animation = animation;
		npc.EyeHeight = def.CapsuleHeight * 0.85f;
		npc.StartSleeping = startSleeping;

		ApplyRetailDefaultsStatic( host, def, npc, senses, tpl );
		return npc;
	}

	private static void ApplyRetailDefaultsStatic( SithMount host, SithNpcDef def, SithNpc npc, SensesLayer senses, SithActorTemplate tpl )
	{
		float scale = host?.UnitScale ?? 400f;
		var profile = SithActorProfile.Resolve( npc.CogProfileName, npc.ActorTemplateName );

		npc.SaberDamageScale = profile.SaberDamageMultiplier;
		npc.BlasterDamageScale = profile.EnergyDamageMultiplier;
		npc.ExplosiveDamageScale = profile.BlastDamageMultiplier;
		npc.ImpactDamageScale = profile.ImpactDamageMultiplier;

		if ( !string.IsNullOrWhiteSpace( npc.AiFileName ) && host?.FindAiFile( npc.AiFileName ) is { } ai )
		{
			npc.SightRange = Math.Clamp( ai.SightDist * scale, 600f, 3600f );
			npc.HearRange = Math.Clamp( ai.HearDist * scale, 300f, 2400f );
			npc.Accuracy = ai.Accuracy > 0f ? ai.Accuracy : 0.25f;

			senses.SightRange = npc.SightRange;
			senses.HearingRange = npc.HearRange;
			senses.FieldOfView = ai.Fov;

			if ( ai.TryGetInstinct( "PrimaryFire", out var pf ) && pf.Length >= 3 && pf[2] > 0f )
				npc.AttackRange = Math.Clamp( pf[2] * scale, 450f, 2400f );
		}
		else
		{
			senses.SightRange = npc.SightRange;
			senses.HearingRange = npc.HearRange;
			senses.FieldOfView = 180f;
		}

		if ( tpl is not null && host?.Templates is { } cat &&
			!string.IsNullOrWhiteSpace( tpl.Weapon ) &&
			cat.TryGetWeapon( tpl.Weapon, out var weap ) )
		{
			if ( weap.Damage > 0f )
				npc.AttackDamage = weap.Damage;
			if ( weap.SpeedJku > 0.1f )
				npc.ProjectileSpeed = weap.SpeedJku * scale;
		}

		if ( def.Archetype == SithAiArchetype.DarkJedi )
		{
			npc.AttackDamage = 25f;
			npc.MeleeRange = def.Id == "gorc" ? 120f : 96f;
		}
		else if ( def.Faction == "sith_rebel" )
		{
			npc.BoltColor = new Color( 0.2f, 1f, 0.35f );
		}

		npc.BlockSoundUrl = host?.FindSoundUrl( "ricochet02.wav" );
		npc.ForceSoundUrl = host?.FindSoundUrl( "forcedestruct01.wav" ) ?? host?.FindSoundUrl( "forceblind01.wav" );
		npc.HitSoundUrl = host?.FindSoundUrl( "sthit01.wav" );
		npc.DeathSoundUrl = host?.FindSoundUrl( "stdie01.wav" );
	}

	protected override void Shutdown()
	{
		if ( _prefab is not null )
			PrefabBuilder.Destroy( _prefab );
		_prefab = null;
	}
}

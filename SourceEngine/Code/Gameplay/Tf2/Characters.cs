namespace Source1.Tf2;

[Library]
public static partial class Characters
{
	static readonly (string Class, string Title, int Health, int Speed, string Melee, bool GiantModel)[] Classes =
	[
		("scout", "Scout", 125, 400, "c_bat", true),
		("soldier", "Soldier", 200, 240, "c_shovel", true),
		("pyro", "Pyro", 175, 300, "c_fireaxe_pyro", true),
		("demo", "Demoman", 175, 280, "c_bottle", true),
		("heavy", "Heavy", 300, 230, null, true),
		("engineer", "Engineer", 125, 300, "c_wrench", false),
		("medic", "Medic", 150, 320, "c_bonesaw", false),
		("sniper", "Sniper", 125, 300, "c_machete", false),
		("spy", "Spy", 125, 320, "c_knife", false)
	];

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		foreach ( var (id, title, health, speed, melee, giantModel) in Classes )
		{
			var weapon = melee is null ? null : $"models/weapons/c_models/{(melee == "c_bat" ? melee : $"{melee}/{melee}")}.mdl";
			foreach ( var blue in new[] { false, true } )
				yield return Walker( blue ? $"{id}_blu" : id, $"{title} ({(blue ? "BLU" : "RED")})", $"models/player/{id}.mdl", health, speed, weapon, blue, voice: title );
			var bot = $"models/bots/{id}/bot_{id}.mdl";
			yield return Walker( $"robot_{id}", $"Robot {title}", bot, health, speed, weapon, blue: true, voice: title, voicePrefix: "MVM_", footstep: "MVM.BotStep" );
			if ( giantModel || id == "medic" )
				yield return Walker( $"giant_{id}", $"Giant {title}", giantModel ? $"models/bots/{id}_boss/bot_{id}_boss.mdl" : bot,
					health, speed, weapon, blue: true, scale: 1.75f, voice: title, voicePrefix: giantModel ? "M_MVM_" : "MVM_", footstep: giantModel ? $"MVM.Giant{title}Step" : null );
		}
		yield return Walker( "sentry_buster", "Sentry Buster", "models/bots/demo/bot_sentry_buster.mdl", 2500, 400, scale: 1.75f, footstep: "MVM.SentryBusterStep" );
		foreach ( var (type, model, height) in new[] { ("A", "bot_worker_a", 68), ("B", "bot_worker2", 62), ("C", "bot_worker3", 87) } )
		{
			foreach ( var blue in new[] { false, true } )
				yield return Walker( $"{model}{(blue ? "_blu" : "")}", $"Worker {type} ({(blue ? "BLU" : "RED")})",
					$"models/bots/bot_worker/{model}.mdl", 100, 80, blue: blue, idle: "idle", move: "idle", height: height, worker: true );
		}
		yield return Walker( "tank_boss", "MvM Tank", "models/bots/boss_bot/boss_tank.mdl", 25000, 75,
			idle: "movement", move: "movement", height: 140, width: 150, configure: TankParts );
		foreach ( var actor in Halloween() ) yield return actor;
		foreach ( var actor in MapCharacters() ) yield return actor;
	}

	static IEnumerable<EntityDefinition> Halloween()
	{
		const string skeleton = "models/bots/skeleton_sniper/skeleton_sniper.mdl";
		yield return Walker( "skeleton", "Skeleton", skeleton, 50, 300 );
		yield return Walker( "mini_skeleton", "Mini Skeleton", skeleton, 50, 300, scale: 0.5f );
		yield return Walker( "skeleton_king", "Skeleton King", "models/bots/skeleton_sniper_boss/skeleton_sniper_boss.mdl", 1000, 300,
			"models/player/items/demo/crown.mdl", scale: 2 );
		yield return Walker( "headless_hatman", "Horseless Headless Horsemann", "models/bots/headless_hatman.mdl", 3000, 400,
			"models/weapons/c_models/c_bigaxe/c_bigaxe.mdl", idle: "Stand_ITEM1", move: "Run_ITEM1", footstep: "Halloween.HeadlessBossFootfalls" );
		yield return Walker( "merasmus", "Merasmus", "models/bots/merasmus/merasmus.mdl", 33750, 300 );
		yield return Walker( "eyeball_boss", "MONOCULUS!", "models/props_halloween/halloween_demoeye.mdl", 8000, 160,
			idle: "lookaround1", move: "lookaround1", flying: true );
		yield return Walker( "ghost", "Ghost", "models/props_halloween/ghost_no_hat.mdl", 100, 90, idle: "idle", move: "idle" );
	}

	static EntityDefinition Walker( string id, string title, string model, int health, int speed, string weapon = null, bool blue = false, float scale = 1, string idle = "stand_MELEE", string move = "run_MELEE", bool flying = false, string footstep = null, float height = 82, float width = 48, System.Action<EntityPrefab> configure = null, string voice = null, string voicePrefix = "", bool worker = false )
		=> new( "tf2", EntityKind.Npc, id, title, model, idle )
		{
			Build = p =>
			{
				var npc = p.Npc<Character>();
				npc.Footstep = footstep;
				npc.PlayerClass = voice;
				if ( voice is not null && string.IsNullOrEmpty( voicePrefix ) )
				{
					var face = p.Root.GetComponent<ActorFace>( true );
					face.RepeatExpression = true;
					face.PhonemeFile = $"player/{Path.GetFileNameWithoutExtension( model )}/phonemes/phonemes";
				}
				npc.VoicePrefix = voicePrefix;
				npc.Worker = worker;
				npc.Idle = idle;
				npc.Move = move;
				npc.Attack = null;
				npc.Passive = true;
				npc.Health = npc.MaxHealth = health;
				npc.MoveSpeed = speed;
				npc.EyeHeight = height * 0.83f;
				p.Root.LocalScale = Vector3.One * scale;
				if ( blue ) p.Renderer.MaterialGroup = "Skin 1";
				if ( flying ) npc.Locomotion = CreatureNpc.Locomotions.Flying;
				else
				{
					p.Navigation( radius: width * 0.5f, height: height, walk: speed * 0.5f, run: speed, opensDoors: true );
					// The spawn menu places by render bounds. Let the body settle onto its collision hull.
					p.Root.GetComponent<Rigidbody>( true ).MotionEnabled = true;
				}
				p.Box( width, height );
				configure?.Invoke( p );
				if ( weapon is not null ) Attach( p, npc.Renderer, weapon );
			}
		};

	static SkinnedModelRenderer Attach( EntityPrefab p, SkinnedModelRenderer body, string model )
	{
		p.AddModel( new GameObject( body.GameObject, true, System.IO.Path.GetFileNameWithoutExtension( model ) ) );
		p.Model.ModelPath = model;
		p.Renderer.BoneMergeTarget = body;
		// MountedModel enables the attachment once its mesh is ready.
		p.Renderer.Enabled = false;
		return p.Renderer;
	}

	static void TankParts( EntityPrefab p )
	{
		const string folder = "models/bots/boss_bot/";
		var body = p.Renderer;
		foreach ( var side in new[] { "l", "r" } )
		{
			var tread = Attach( p, body, $"{folder}tank_track_{side}.mdl" );
			tread.GameObject.AddComponent<TankTrack>().Renderer = tread;
		}
		Attach( p, body, $"{folder}bomb_mechanism.mdl" );
	}
}

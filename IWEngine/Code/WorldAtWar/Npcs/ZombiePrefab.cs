using IWEngine.WorldAtWar.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace IWEngine.WorldAtWar;

/// <summary>Puts an enemy in the spawn menu.</summary>
sealed class ZombiePrefab( ZombieKind kind, string[] bodies, string[] heads, ZombieClip idle, ZombieClip[] gaits, ZombieClip[] attacks, ZombieClip[] deaths, ZombieClip[] rises, ZombieClip[] crossings, ZombieClip[] tears, ZombieClip[] reaches, ZombieClip[] taunts ) : ResourceLoader<GameMount>
{
	const float Slowest = 10, Fastest = 400;
	PrefabFile _prefab;
	ZombieClip[] Crawls { get; init; }
	ZombieClip[] HandWalks { get; init; }
	ZombieClip[] CrawlAttacks { get; init; }
	ZombieClip[] CrawlTears { get; init; }

	static string GraphPath( ZombieKind kind ) => $"animations/{kind.Rig}/npc_{kind.Id}";

	/// <summary>Add an enemy with its animation graph, if the game has all of its parts.</summary>
	public static bool Register( MountContext context, GameMount host, ZombieKind kind, AnimationRig rig, string[] models )
	{
		// Models without a limb are for when it gets shot off
		string[] FindModels( string[] starts ) => models.Where( path => System.IO.Path.GetFileName( path ) is var name && !name.Contains( "_g_" ) && !name.EndsWith( "behead" ) && starts.Any( x => name.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) )
			.Select( x => $"mount://{GameMount.Id}/{x}.vmdl" ).ToArray();
		ZoneAnimation[] FindClips( string[] starts, int most ) => starts.SelectMany( x =>
		{
			var found = rig.FindAll( x ).ToArray();
			// A whole name means just that one, not its variations
			return found.Where( clip => clip.Name.Equals( x, StringComparison.OrdinalIgnoreCase ) ) is var exact && exact.Any() ? exact : found.Take( most );
		} ).Distinct().ToArray();

		var bodies = FindModels( kind.Bodies );
		var idle = FindClips( kind.Idle, 1 );
		var gaits = FindClips( kind.Gaits, 4 ).Where( x => x.Looping && x.Speed is > Slowest and < Fastest ).ToArray();
		var attacks = FindClips( kind.Attacks, 4 );
		var deaths = FindClips( kind.Deaths, 3 );
		var rises = FindClips( kind.Rises, 1 );
		var (crossings, tears, reaches, taunts) = (FindClips( kind.Crossings, 0 ), FindClips( kind.Tears, 0 ), FindClips( kind.Reaches, 0 ), FindClips( kind.Taunts, 0 ));
		var (crawls, handWalks, crawlAttacks, crawlTears) = (FindClips( kind.Crawls, 0 ), FindClips( kind.HandWalks, 0 ), FindClips( kind.CrawlAttacks, 0 ), FindClips( kind.CrawlTears, 0 ));
		if ( bodies.Length == 0 || gaits.Length == 0 || attacks.Length == 0 ) return false;

		var clips = idle.Concat( gaits ).Concat( attacks ).Concat( deaths ).Concat( rises ).Concat( crawls ).Concat( handWalks ).Concat( crawlAttacks ).Distinct().ToArray();
		var spares = crossings.Concat( tears ).Concat( crawlTears ).Concat( reaches ).Concat( taunts ).Distinct().ToArray();
		context.Add( ResourceType.AnimationGraph, GraphPath( kind ), new ClipGraph( rig.SkeletonPath, clips.Select( x => (x.Name, rig.ClipPath( x.Name )) ).ToArray(),
			x => rises.Any( rise => rise.Name == x ) ? 0 : 0.2f, () => rig.Prepare( clips.Concat( spares ).Select( x => x.Name ) ),
			spares.Length > 0 ? spares.Select( x => (x.Name, rig.ClipPath( x.Name )) ).ToArray() : null ) );

		ZombieClip[] DescribeAll( ZoneAnimation[] animations, string start ) => animations.Select( x => Describe( x, kind.Voice, start ) ).ToArray();
		var loader = new ZombiePrefab( kind, bodies, FindModels( kind.Heads ), DescribeAll( idle, null ).FirstOrDefault(), DescribeAll( gaits, null ), DescribeAll( attacks, kind.Voice.Attack ), DescribeAll( deaths, kind.Voice.Death ), DescribeAll( rises, null ),
			DescribeAll( crossings, null ), DescribeAll( tears, null ), DescribeAll( reaches, kind.Voice.Attack ), DescribeAll( taunts, null ) )
		{
			Crawls = DescribeAll( crawls, null ),
			HandWalks = DescribeAll( handWalks, null ),
			CrawlAttacks = DescribeAll( crawlAttacks, kind.Voice.Attack ),
			CrawlTears = DescribeAll( crawlTears, null )
		};
		loader.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, $"entities/npcs/{kind.Id}.prefab", loader );
		return true;
	}

	/// <param name="start">What it cries out with, if the animation doesn't say.</param>
	static ZombieClip Describe( ZoneAnimation animation, ZombieVoice voice, string start )
	{
		var hits = animation.Events.Where( x => x.Name is "fire" or "dog_melee" ).Select( x => x.Time ).ToArray();
		// Some mark a step twice, once with the sound of it
		bool named = animation.Events.Any( x => x.Name.StartsWith( "sndnt#step" ) );
		var cues = animation.Events.Select( x => Cue( x.Name, x.Time, voice, named ) ).Where( x => x.Sound is not null ).ToList();
		if ( start is not null && !cues.Any( x => x.Voice ) ) cues.Add( new( 0, start, true ) );
		return new()
		{
			Name = animation.Name,
			Duration = animation.Duration,
			Speed = animation.Speed,
			Hits = hits.Length > 0 ? hits : [animation.Duration / 2],
			BreaksAt = animation.Events.Where( x => x.Name == "board" ).Select( x => x.Time ).FirstOrDefault( animation.Duration / 2 ),
			Way = Steps( animation ),
			LimpAt = animation.Events.Where( x => x.Name == "start_ragdoll" ).Select( x => x.Time ).FirstOrDefault( animation.Duration ),
			OutAt = animation.Events.Where( x => x.Name.StartsWith( "deathout" ) ).Select( x => x.Time ).FirstOrDefault( animation.Duration / 2 ),
			Cues = cues.OrderBy( x => x.Time ).ToList()
		};
	}

	const float StepTime = 1 / 15f;

	/// <summary>Animations only say where the body is at some of their frames.</summary>
	static List<Vector3> Steps( ZoneAnimation animation )
	{
		var way = animation.Way;
		if ( way.Length < 2 ) return [];
		int count = Math.Max( 2, (int)MathF.Ceiling( animation.Duration / StepTime ) + 1 ), at = 0;
		var steps = new List<Vector3>();
		for ( int i = 0; i < count; i++ )
		{
			float frame = (float)i / (count - 1) * animation.LastFrame;
			while ( at < way.Length - 2 && way[at + 1].Frame < frame ) at++;
			var (from, to) = (way[at], way[at + 1]);
			steps.Add( Vector3.Lerp( from.At, to.At, to.Frame > from.Frame ? Math.Clamp( (frame - from.Frame) / (to.Frame - from.Frame), 0, 1 ) : 1 ) );
		}
		return steps;
	}

	/// <summary>Animations name most of their sounds.</summary>
	static ZombieCue Cue( string name, float time, ZombieVoice voice, bool named )
	{
		if ( name.StartsWith( "footstep_" ) || name.StartsWith( "dogstep_" ) ) return named ? default : new( time, voice.Step, false );
		if ( name.StartsWith( "bodyfall" ) ) return new( time, "bodyfall_dirt_large", false );
		if ( name == "sound_dog_attack_jump" ) return new( time, voice.Attack, true );
		return name.StartsWith( "sndnt#" ) ? new( time, name[6..], name.Contains( "_vocals" ) || name.Contains( "_vox" ) ) : default;
	}

	// The models aren't loaded here, as that would hold up the game: zombies load their own when they spawn
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", bodies[0] ).WithMetadata( "PreviewSequence", "idle" );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, kind.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "npc", "removable" );

			var visual = new GameObject( root, true, "Model" );
			// Hidden until they have a model, as empty renderers show a white box
			var renderer = visual.AddComponent<SkinnedModelRenderer>( false );
			renderer.UseAnimGraph = true;

			SkinnedModelRenderer head = null;
			if ( heads.Length > 0 )
			{
				head = new GameObject( visual, true, "Head" ).AddComponent<SkinnedModelRenderer>( false );
				head.BoneMergeTarget = renderer;
			}
			foreach ( var part in new[] { renderer, head } )
			{
				if ( part is null ) continue;
				var hitboxes = part.AddComponent<ModelHitboxes>();
				hitboxes.Renderer = part;
				hitboxes.Target = root;
			}

			var hull = new GameObject( root, true, "Collider" );
			// Bullets go past this and hit the body itself
			hull.Tags.Add( "playercontroller" );
			var capsule = hull.AddComponent<CapsuleCollider>();
			capsule.Radius = kind.Radius;
			capsule.Start = Vector3.Up * kind.Radius;
			capsule.End = Vector3.Up * MathF.Max( kind.Radius + 1, kind.Height - kind.Radius );

			var body = root.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.EnableImpactDamage = false;
			body.CollisionEventsEnabled = true;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var agent = root.AddComponent<NavMeshAgent>();
			agent.Radius = kind.Radius;
			agent.Height = kind.Height;
			agent.Acceleration = 2000;
			root.AddComponent<NavigationLayer>().MovementMode = NavigationLayer.MovementModes.Kinematic;

			var senses = root.AddComponent<SensesLayer>();
			senses.SightRange = 4000;
			senses.HearingRange = 1500;
			senses.FieldOfView = 360;
			var animation = root.AddComponent<AnimationLayer>();
			animation.EnableFootstepSounds = false;

			var npc = root.AddComponent<WarZombie>();
			npc.DisplayName = kind.Title;
			npc.Faction = Factions.Monster;
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.Head = head;
			npc.Bodies = [.. bodies];
			npc.Heads = [.. heads];
			npc.AnimationGraph = $"mount://{GameMount.Id}/{GraphPath( kind )}.ag";
			npc.Idle = idle;
			npc.Gaits = [.. gaits];
			npc.Attacks = [.. attacks];
			npc.Deaths = [.. deaths];
			npc.Crawls = [.. Crawls];
			npc.HandWalks = [.. HandWalks];
			npc.CrawlAttacks = [.. CrawlAttacks];
			npc.CrawlTears = [.. CrawlTears];
			npc.Rises = [.. rises];
			npc.Crossings = [.. crossings];
			npc.Tears = [.. tears];
			npc.Reaches = [.. reaches];
			npc.Taunts = [.. taunts];
			npc.Fall = kind.Fall;
			npc.Voice = kind.Voice;
			npc.Health = kind.Health;
			npc.Damage = kind.Damage;
			npc.AttackRange = kind.Range;
			npc.EyeHeight = kind.Height * 0.88f;
		}
		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}

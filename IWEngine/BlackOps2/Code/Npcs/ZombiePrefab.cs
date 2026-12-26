using BlackOps2.Formats;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace BlackOps2;

/// <summary>Puts an enemy in the spawn menu.</summary>
sealed class ZombiePrefab( ZombieKind kind, string[] bodies, string[] heads, ZombieClip idle, ZombieClip[] gaits, ZombieClip[] attacks, ZombieClip[] deaths ) : ResourceLoader<GameMount>
{
	ZombieClip[] Crawls { get; init; }
	ZombieClip[] CrawlAttacks { get; init; }
	ZombieClip[] CrawlDeaths { get; init; }
	ZombieClip[] Rises { get; init; }
	ZombieClip[] BuriedDeaths { get; init; }
	ZombieClip[] RisingDeaths { get; init; }
	ZombieClip[] Reactions { get; init; }
	ZombieClip[] Tears { get; init; }
	ZombieClip[] Reaches { get; init; }
	ZombieClip[] Climbs { get; init; }
	ZombieClip[] Crossings { get; init; }
	PrefabFile _prefab;

	static string GraphPath( ZombieKind kind ) => $"animations/{kind.Rig}/npc_{kind.Id}";

	/// <summary>Add an enemy with its animation graph, if the game has all of its parts.</summary>
	public static bool Register( MountContext context, GameMount host, ZombieKind kind, AnimationRig rig, string[] models )
	{
		// Models without a hat or limb are for when it gets shot off
		string[] FindModels( string[] starts ) => models.Where( path => System.IO.Path.GetFileName( path ) is var name && !name.Contains( "_g_" ) && !name.Contains( "nohat" ) && !name.EndsWith( "off" )
			&& !name.EndsWith( "clean" ) && !name.EndsWith( "behead" ) && !name.EndsWith( "_blueeyes" ) && starts.Any( x => name.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) )
			.Select( x => $"mount://{host.Ident}/{x}.vmdl" ).ToArray();
		ZoneAnimation[] FindClips( string[] starts, int most ) => starts.SelectMany( x =>
		{
			var found = rig.Find( kind.Prefix + x ).ToArray();
			// A whole name means just that one, not its variations
			return found.Where( clip => clip.Name.Equals( kind.Prefix + x, StringComparison.OrdinalIgnoreCase ) ) is var exact && exact.Any() ? exact : found.Take( most );
		} ).Distinct().ToArray();

		var bodies = FindModels( kind.Bodies );
		var idle = FindClips( kind.Idle, 1 );
		var gaits = FindClips( kind.Gaits, 4 ).Where( x => x.Looping && x.Speed is > 10 and < 260 ).ToArray();
		var attacks = FindClips( kind.Attacks, 4 );
		var deaths = FindClips( kind.Deaths, 3 );
		var crawls = FindClips( kind.Crawls, 6 ).Where( x => x.Looping && x.Speed is > 10 and < 260 ).ToArray();
		var crawlAttacks = FindClips( kind.CrawlAttacks, 2 );
		var crawlDeaths = FindClips( kind.CrawlDeaths, 2 );
		var rises = FindClips( kind.Rises, 1 );
		var buriedDeaths = FindClips( kind.BuriedDeaths, 1 );
		var risingDeaths = FindClips( kind.RisingDeaths, 1 );
		var reactions = FindClips( kind.Reactions, 2 );
		// Between grabbing and pulling they only hold on
		var tears = FindClips( kind.Tears, 99 ).Where( x => !x.Name.EndsWith( "_hold" ) ).ToArray();
		var reaches = FindClips( kind.Reaches, 9 );
		var climbs = FindClips( kind.Climbs, 9 );
		// Not those for vehicles and lifts, which move
		var crossings = FindClips( kind.Crossings, 99 ).Where( x => !x.Name.Contains( "markiv" ) && !x.Name.Contains( "elevator" ) && !x.Name.Contains( "bus_" ) && !x.Name.Contains( "stumble" ) ).ToArray();
		var spares = tears.Concat( reaches ).Concat( climbs ).Concat( crossings ).Distinct().ToArray();
		if ( bodies.Length == 0 || gaits.Length == 0 || attacks.Length == 0 ) return false;

		var clips = idle.Concat( gaits ).Concat( attacks ).Concat( deaths ).Concat( crawls ).Concat( crawlAttacks ).Concat( crawlDeaths ).Concat( rises ).Concat( buriedDeaths ).Concat( risingDeaths ).Concat( reactions ).Distinct().ToArray();
		context.Add( ResourceType.AnimationGraph, GraphPath( kind ), new ClipGraph( rig.SkeletonPath,
			clips.Select( x => (x.Name, rig.ClipPath( x.Name )) ).ToArray(), x => rises.Any( rise => rise.Name == x ) ? 0 : 0.2f, () => rig.Prepare( clips.Concat( spares ).Select( x => x.Name ) ),
			spares.Length > 0 ? spares.Select( x => (x.Name, rig.ClipPath( x.Name )) ).ToArray() : null ) );

		ZombieClip[] DescribeAll( ZoneAnimation[] animations, string start ) => animations.Select( x => Describe( x, kind.Voice, start ) ).ToArray();
		var loader = new ZombiePrefab( kind, bodies, FindModels( kind.Heads ), DescribeAll( idle, null ).FirstOrDefault(),
			DescribeAll( gaits, null ), DescribeAll( attacks, kind.Voice.Attack ), DescribeAll( deaths, kind.Voice.Death ) )
		{
			Crawls = DescribeAll( crawls, null ),
			CrawlAttacks = DescribeAll( crawlAttacks, kind.Voice.Attack ),
			CrawlDeaths = DescribeAll( crawlDeaths, kind.Voice.Death ),
			Rises = DescribeAll( rises, null ),
			BuriedDeaths = DescribeAll( buriedDeaths, kind.Voice.Death ),
			RisingDeaths = DescribeAll( risingDeaths, kind.Voice.Death ),
			Reactions = DescribeAll( reactions, null ),
			Tears = DescribeAll( tears, null ),
			Reaches = DescribeAll( reaches, kind.Voice.Attack ),
			Climbs = DescribeAll( climbs, null ),
			Crossings = DescribeAll( crossings, null )
		};
		loader.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, $"entities/npcs/{kind.Id}.prefab", loader );
		return true;
	}

	/// <param name="start">What it cries out with, if the animation doesn't say.</param>
	static ZombieClip Describe( ZoneAnimation animation, ZombieVoice voice, string start )
	{
		// Swings are marked "fire", or with the bone that hits
		var hits = animation.Events.Where( x => x.Name == "fire" || x.Name.StartsWith( "j_" ) ).Select( x => x.Time ).ToArray();
		var cues = animation.Events.Select( x => Cue( x.Name, x.Time, voice ) ).Where( x => x.Sound is not null ).ToList();
		if ( start is not null && !cues.Any( x => x.Voice ) ) cues.Add( new( 0, start, true ) );
		return new()
		{
			Name = animation.Name,
			Duration = animation.Duration,
			LimpAt = animation.Events.Where( x => x.Name == "start_ragdoll" ).Select( x => x.Time ).FirstOrDefault( animation.Duration ),
			Speed = animation.Speed,
			Hits = hits.Length > 0 ? hits : [animation.Duration / 2],
			OutAt = animation.Events.Where( x => x.Name.StartsWith( "death" ) ).Select( x => x.Time ).FirstOrDefault( animation.Duration / 2 ),
			Cues = cues.OrderBy( x => x.Time ).ToList(),
			Way = Sample( animation ),
			BreaksAt = animation.Events.Where( x => x.Name == "destroy_piece" ).Select( x => x.Time ).FirstOrDefault()
		};
	}

	const int WaySteps = 12;

	static List<Vector3> Sample( ZoneAnimation animation )
	{
		if ( animation.Way.Length == 0 ) return [];
		return Enumerable.Range( 0, WaySteps + 1 ).Select( x => WayAt( animation, animation.LastFrame * x / (float)WaySteps ) ).ToList();
	}

	/// <summary>Where something is at a frame, between its keys.</summary>
	internal static Vector3 WayAt( ZoneAnimation animation, float frame )
	{
		var way = animation.Way;
		int next = Array.FindIndex( way, x => x.Frame >= frame );
		if ( next < 0 ) next = way.Length - 1;
		if ( next == 0 ) return new Vector3( way[0].At.X, way[0].At.Y, way[0].At.Z );
		var at = System.Numerics.Vector3.Lerp( way[next - 1].At, way[next].At, Math.Clamp( (frame - way[next - 1].Frame) / Math.Max( 1, way[next].Frame - way[next - 1].Frame ), 0, 1 ) );
		return new Vector3( at.X, at.Y, at.Z );
	}

	/// <summary>Animations name most of their sounds. Voices are left open, for the game to pick one that suits the enemy.</summary>
	static ZombieCue Cue( string name, float time, ZombieVoice voice )
	{
		if ( name.StartsWith( "footstep_" ) ) return new( time, voice.Step, false );
		if ( name.StartsWith( "bodyfall" ) ) return new( time, "fly_bodyfall_generic_npc", false );
		if ( !name.StartsWith( "sndnt#" ) ) return default;
		name = name[6..];
		if ( !name.Contains( "_vocals_" ) ) return new( time, name, name.Contains( "_vox_" ) );
		return new( time, name[(name.LastIndexOf( '_' ) + 1)..] switch
		{
			"attack" => voice.Attack,
			"sprint" => voice.Chase,
			"death" => voice.Death,
			_ => voice.Ambient
		}, true );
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
			root.Tags.Add( "npc", "removable", Zombie.ThroughTag );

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

			var npc = root.AddComponent<Zombie>();
			npc.DisplayName = kind.Title;
			npc.Faction = Factions.Monster;
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.Head = head;
			npc.Bodies = [.. bodies];
			npc.Heads = [.. heads];
			npc.AnimationGraph = $"mount://{Host.Ident}/{GraphPath( kind )}.ag";
			npc.Idle = idle;
			npc.Gaits = [.. gaits];
			npc.Attacks = [.. attacks];
			npc.Deaths = [.. deaths];
			npc.Crawls = [.. Crawls];
			npc.CrawlAttacks = [.. CrawlAttacks];
			npc.CrawlDeaths = [.. CrawlDeaths];
			npc.Rises = [.. Rises];
			npc.BuriedDeaths = [.. BuriedDeaths];
			npc.RisingDeaths = [.. RisingDeaths];
			npc.Reactions = [.. Reactions];
			npc.Tears = [.. Tears];
			npc.Reaches = [.. Reaches];
			npc.Climbs = [.. Climbs];
			npc.Crossings = [.. Crossings];
			npc.Eyes = kind.Eyes;
			npc.Fall = kind.Fall;
			npc.Voice = kind.Voice;
			npc.Health = kind.Health;
			npc.IsOrdinary = kind.Ordinary;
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

using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>
/// A small stand-in for the game's director: it keeps wandering common infected around the players, spawned out of their
/// sight, and sends a mob at them now and then. Pressing the radio calls a mob at once, like a finale's radio.
/// A mob is the game's panic event: the horde's distant scream, every infected enraged and running at the survivors,
/// and the zombat music until the horde is beaten.
/// </summary>
[Title( "Horde Director" ), Category( "Left 4 Dead" )]
public sealed class HordeDirector : Component, Component.IPressable
{
	[Property] public string MountName { get; set; }
	/// <summary>z_common_limit: no spawn while this many of its infected live.</summary>
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public int CommonLimit { get; set; } = 30;
	/// <summary>Infected kept wandering near the players between mobs.</summary>
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public int Wanderers { get; set; } = 10;
	/// <summary>z_mob_spawn_min_size / z_mob_spawn_max_size.</summary>
	[Property] public RangedFloat MobSize { get; set; } = new( 10, 30 );
	/// <summary>z_mob_spawn_min_interval_normal / z_mob_spawn_max_interval_normal, in seconds.</summary>
	[Property] public RangedFloat MobInterval { get; set; } = new( 90, 180 );
	[Property] public RangedFloat SpawnDistance { get; set; } = new( 600, 1500 );
	/// <summary>Plays the zombat music during a horde. The scream and the yells play either way.</summary>
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public bool Music { get; set; }
	/// <summary>Sends special infected after the players now and then, as the director spawns its special infected.</summary>
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public bool SpecialInfected { get; set; } = true;
	/// <summary>director_special_initial_spawn_delay_min / _max, in seconds.</summary>
	[Property] public RangedFloat SpecialInitialDelay { get; set; } = new( 30, 60 );
	/// <summary>director_special_respawn_interval, in seconds after the last one died.</summary>
	[Property] public float SpecialRespawnInterval { get; set; } = 45;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		foreach ( var mount in new[] { "l4d", "l4d2" } )
			yield return new( mount, EntityKind.Building, "horde_director", "Horde Director", "models/props/terror/hamradio.mdl", "idle" )
			{
				Description = "Spawns wandering infected and hordes around players",
				RequiredPrefabs = ["entities/npcs/common_infected.prefab", "entities/npcs/hunter.prefab"],
				Build = p =>
				{
					p.Root.NetworkMode = NetworkMode.Object;
					p.AddModel( p.Root );
					p.Model.Collider = p.Root.AddComponent<ModelCollider>();
					p.Root.AddComponent<Rigidbody>();
					p.Root.AddComponent<HordeDirector>().MountName = mount;
				}
			};
	}

	readonly List<CreatureNpc> _infected = [];
	readonly HashSet<CreatureNpc> _mob = [];
	TimeUntil _nextMob, _nextSpawn;
	[Property] public int SpecialLimit { get; set; } = 3;
	[Property, ClientEditable, Sync( SyncFlags.FromHost )] public bool Bosses { get; set; } = true;
	/// <summary>director_tank_min_interval / _max_interval, in seconds.</summary>
	[Property] public RangedFloat BossInterval { get; set; } = new( 350, 500 );
	TimeUntil _nextBoss;
	string[] _specialKinds;
	readonly Dictionary<string, SpecialInfected> _specials = new();
	readonly Dictionary<string, TimeUntil> _nextSpecial = new();
	TimeSince _hordeStarted;
	[Sync( SyncFlags.FromHost )] int MobRemaining { get; set; }
	/// <summary>A mob is on: still spawning, or some of it still alive and near the survivors. The music plays while it is.</summary>
	[Sync( SyncFlags.FromHost )] public bool Horde { get; private set; }
	SoundHandle _music;
	int _musicVariant, _musicStep;

	protected override void OnStart()
	{
		_nextMob = MobInterval.GetValue();
		_nextBoss = BossInterval.GetValue();
		_specialKinds = MountName == "l4d2" ? ["hunter", "smoker", "boomer", "jockey", "charger", "spitter"] : ["hunter", "smoker", "boomer"];
		foreach ( var kind in _specialKinds ) _nextSpecial[kind] = SpecialInitialDelay.GetValue();
	}

	bool IPressable.CanPress( IPressable.Event e ) => !Horde;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Call the horde", "campaign", null );
	bool IPressable.Press( IPressable.Event e )
	{
		StartMob();
		return true;
	}

	[Rpc.Host]
	internal void StartMob()
	{
		if ( Horde ) return;
		Horde = true;
		_hordeStarted = 0;
		MobRemaining = MobSize.GetValue().CeilToInt();
		// The panic wakes every infected already about, not only the ones the mob brings
		var players = Scene.GetAllComponents<PlayerController>().Where( x => x.IsValid() && Npcs.HealthOf( x.GameObject ) is { Health: > 0 } ).ToArray();
		foreach ( var npc in Scene.GetAllComponents<CommonInfected>() )
			if ( npc.Health > 0 ) Rush( npc, players );
		HordeCall();
	}

	/// <summary>Host: sends an infected at the survivor nearest it, alerted, as a mob member.</summary>
	void Rush( CreatureNpc npc, PlayerController[] players )
	{
		// Under notarget the mob still comes, but nobody tells it where the players are
		if ( players.Length == 0 || NpcConVars.NoTarget ) return;
		npc.SetSquadGoal( null, null, players.MinBy( x => x.WorldPosition.DistanceSquared( npc.WorldPosition ) ).GameObject );
		npc.GetComponent<InfectedState>()?.Alert();
		_mob.Add( npc );
	}

	/// <summary>Event.ZombieChoir, the horde's scream heard across the map, and a few of the infected about yelling as they're enraged.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HordeCall()
	{
		if ( Application.IsHeadless ) return;
		PlayLocal( "Event.ZombieChoir" );
		if ( Sounds.Sound( "Zombie.BecomeEnraged", MountName ) is not { } yell ) return;
		foreach ( var npc in Scene.GetAllComponents<CommonInfected>().Where( x => x.Health > 0 ).Take( 6 ) )
			npc.GameObject.PlaySound( yell );
	}

	SoundHandle PlayLocal( string name )
	{
		if ( Sounds.Sound( name, MountName ) is not { } sound ) return null;
		var handle = Sound.Play( sound );
		if ( !handle.IsValid() ) return null;
		handle.ListenLocal = true;
		handle.SpacialBlend = 0;
		handle.DistanceAttenuation = false;
		handle.OcclusionEnabled = false;
		return handle;
	}

	/// <summary>
	/// The zombat music, as its sound scripts' MusicAutoQueue chains it: one of the Event.Zombat_Intro_N stings, then
	/// Event.Zombat_N, then Event.Zombat_A_N and Event.Zombat_B_N in turn until the horde is over.
	/// </summary>
	protected override void OnUpdate()
	{
		if ( Application.IsHeadless ) return;
		if ( !Horde || !Music )
		{
			if ( _music.IsValid() ) _music.Stop( 2 );
			_music = null;
			_musicStep = 0;
			return;
		}
		if ( _music.IsValid() && !_music.IsStopped ) return;
		if ( _musicStep == 0 ) _musicVariant = Game.Random.Next( 1, 12 );
		var name = _musicStep switch
		{
			0 => $"Event.Zombat_Intro_{_musicVariant}",
			1 => $"Event.Zombat_{_musicVariant}",
			_ => _musicStep % 2 == 0 ? $"Event.Zombat_A_{_musicVariant}" : $"Event.Zombat_B_{_musicVariant}"
		};
		_musicStep++;
		_music = PlayLocal( name );
	}

	protected override void OnDestroy()
	{
		if ( _music.IsValid() ) _music.Stop();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !NpcConVars.Enabled || _nextSpawn > 0 ) return;
		// A few a second, so a mob pours in rather than appearing at once
		_nextSpawn = 0.25f;
		var players = Scene.GetAllComponents<PlayerController>().Where( x => x.IsValid() && Npcs.HealthOf( x.GameObject ) is { Health: > 0 } ).ToArray();
		_infected.RemoveAll( npc => !npc.IsValid() || npc.Health <= 0 || Stranded( npc, players ) );
		// One that lost the survivors, stuck or left far behind, no longer holds the horde open
		_mob.RemoveWhere( npc => !npc.IsValid() || npc.Health <= 0 || players.All( x => x.WorldPosition.Distance( npc.WorldPosition ) > SpawnDistance.Max ) );
		// notarget turned on mid-horde: call the mob off the players, and it no longer holds the horde open
		if ( NpcConVars.NoTarget )
		{
			foreach ( var member in _mob ) member.SetSquadGoal( null, null, null );
			_mob.Clear();
		}
		// A mob that can't find room to spawn gives up, so its music doesn't play forever
		if ( _hordeStarted > 60 ) MobRemaining = 0;
		if ( Horde && MobRemaining == 0 && _mob.Count == 0 )
		{
			Horde = false;
			// The game's mob timer only runs between hordes, so the next one is a full interval after this one is beaten
			_nextMob = MobInterval.GetValue();
		}
		if ( _nextMob <= 0 && !Horde ) StartMob();

		if ( SpecialInfected && players.Length > 0 ) SpawnSpecial( players );

		var mob = MobRemaining > 0;
		if ( _infected.Count >= CommonLimit || (!mob && _infected.Count >= Wanderers) ) return;
		if ( players.Length == 0 ) return;
		var target = Game.Random.FromArray( players );
		if ( HiddenSpot( target.WorldPosition, players ) is not { } spot ) return;

		var prefab = Entities.Prefab( MountName, "common_infected" );
		if ( prefab is null || GameObject.GetPrefab( prefab.ResourcePath ) is not { } template ) return;
		var forward = (target.WorldPosition - spot).WithZ( 0 );
		var child = template.Clone( new Transform( spot, Rotation.LookAt( forward ) ) );
		if ( child.GetComponent<CreatureNpc>( true ) is not { } npc )
		{
			child.Destroy();
			return;
		}
		// A mob knows where the survivors are and runs at them; a wanderer only finds them by sight or sound
		if ( mob )
		{
			Rush( npc, players );
			MobRemaining--;
		}
		_infected.Add( npc );
		child.NetworkSpawn();
	}

	/// <summary>Host: one of each special at a time, out of sight, sent after the survivor nearest it.</summary>
	void SpawnSpecial( PlayerController[] players )
	{
		foreach ( var (kind, alive) in _specials.ToArray() )
		{
			if ( alive.IsValid() && alive.Health > 0 && !Stranded( alive, players ) ) continue;
			_specials.Remove( kind );
			_nextSpecial[kind] = SpecialRespawnInterval;
		}

		if ( Bosses && _nextBoss <= 0 && !_specials.ContainsKey( "witch" ) && !_specials.ContainsKey( "tank" ) )
		{
			SpawnSpecial( Game.Random.Int( 0, 1 ) == 0 ? "witch" : "tank", players );
			_nextBoss = _specials.ContainsKey( "witch" ) || _specials.ContainsKey( "tank" ) ? BossInterval.GetValue() : 5;
		}
		if ( _specialKinds.Count( _specials.ContainsKey ) >= SpecialLimit ) return;
		var ready = _specialKinds.Where( kind => !_specials.ContainsKey( kind ) && _nextSpecial[kind] <= 0 ).ToArray();
		if ( ready.Length > 0 ) SpawnSpecial( Game.Random.FromArray( ready ), players );
	}

	void SpawnSpecial( string kind, PlayerController[] players )
	{
		_nextSpecial[kind] = 5;
		if ( HiddenSpot( Game.Random.FromArray( players ).WorldPosition, players ) is not { } spot ) return;
		var prefab = Entities.Prefab( MountName, kind );
		if ( prefab is null || GameObject.GetPrefab( prefab.ResourcePath ) is not { } template ) return;
		var nearest = players.MinBy( x => x.WorldPosition.DistanceSquared( spot ) );
		var child = template.Clone( new Transform( spot, Rotation.LookAt( (nearest.WorldPosition - spot).WithZ( 0 ) ) ) );
		if ( child.GetComponent<SpecialInfected>( true ) is not { } special )
		{
			child.Destroy();
			return;
		}
		if ( !NpcConVars.NoTarget && special is not Witch ) special.Hunt( nearest.GameObject );
		_specials[kind] = special;
		_nextSpecial[kind] = SpecialRespawnInterval;
		child.NetworkSpawn();
	}

	/// <summary>A navmesh point in the spawn ring around the target that no player can see, as the director spawns behind the survivors' backs.</summary>
	Vector3? HiddenSpot( Vector3 around, PlayerController[] players )
	{
		var goal = Scene.NavMesh.GetClosestPoint( around, 128 ) ?? around;
		for ( var i = 0; i < 8; i++ )
		{
			if ( Scene.NavMesh.GetRandomPoint( around, SpawnDistance.Max ) is not { } spot ) continue;
			if ( spot.Distance( around ) < SpawnDistance.Min ) continue;
			if ( players.Any( x => x.WorldPosition.Distance( spot ) < SpawnDistance.Min || Sees( x, spot ) ) ) continue;
			// The director spawns on nav areas the survivors' own area connects to: a navmesh island it can't walk off is no spawn
			if ( Scene.NavMesh.GetSimplePath( spot, goal ) is not { Count: > 0 } path || path[^1].Distance( goal ) > 16 ) continue;
			return spot;
		}
		return null;
	}

	/// <summary>In front of the player and not behind the world: an open map has few blocked spots, so behind the player counts as hidden.</summary>
	bool Sees( PlayerController player, Vector3 spot )
	{
		var head = spot + Vector3.Up * 64;
		return player.EyeAngles.Forward.Dot( (head - player.EyePosition).Normal ) > 0.3f
			&& !Scene.Trace.Ray( player.EyePosition, head ).WithTag( "world" ).Run().Hit;
	}

	/// <summary>The director culls infected the survivors left far behind, out of sight, so they don't hold the limits forever.</summary>
	bool Stranded( CreatureNpc npc, PlayerController[] players )
	{
		if ( players.Length == 0 || players.Any( x => x.WorldPosition.Distance( npc.WorldPosition ) < SpawnDistance.Max * 2 || Sees( x, npc.WorldPosition ) ) ) return false;
		npc.GameObject.Destroy();
		return true;
	}
}

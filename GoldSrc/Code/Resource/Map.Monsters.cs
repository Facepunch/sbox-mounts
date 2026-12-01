using System;
using GoldSrc.Bsp;
using GoldSrc.HalfLife;

namespace GoldSrc.Maps;

/// <summary>
/// Monsters and the scripted_sequences that pose them.
/// </summary>
partial class MapBuilder
{
	/// <summary>
	/// The model each monster sets in its Spawn(). monster_generic is the only one that carries
	/// its own, in a "model" key.
	/// </summary>
	private static string MonsterModel( Entity entity ) => entity.ClassName switch
	{
		"monster_barney" => "models/barney.mdl",
		"monster_scientist" or "monster_sitting_scientist" => "models/scientist.mdl",
		"monster_gman" => "models/gman.mdl",
		"monster_generic" => entity.GetString( "model" ),
		_ => null
	};

	/// <summary>
	/// A sitting scientist picks one of five poses; everyone else is left to the Monster component,
	/// which resolves the model's own idle.
	/// </summary>
	private static string MonsterIdle( Entity entity ) => entity.ClassName switch
	{
		"monster_sitting_scientist" => SitPoses[Random.Shared.Next( SitPoses.Length )],
		_ => null
	};

	/// <summary>
	/// "sitlookleft" and the four sequences after it, which is what m_baseSequence + 0..4 lands on.
	/// Verified against scientist.mdl, sequences 71-75.
	/// </summary>
	private static readonly string[] SitPoses =
		["sitlookleft", "sitlookright", "sitscared", "sitting2", "sitting3"];

	// CPushable uses SOLID_BBOX, including chairs built as movable brushes.
	private IEnumerable<BBox> PushableBounds( BspFile bsp )
	{
		foreach ( var entity in bsp.Entities )
		{
			if ( entity.ClassName != "func_pushable" || entity.BrushModelIndex <= 0 || entity.BrushModelIndex >= bsp.Models.Length ) continue;
			var model = bsp.Models[entity.BrushModelIndex];
			var offset = entity.Origin + Vector3.Up;
			yield return new BBox( model.Mins + offset, model.Maxs + offset );
		}
	}

	private Vector3 PlacePerson( BspFile bsp, Vector3 origin, Npc npc )
	{
		var radius = npc.Definition.Radius;
		var mins = new Vector3( -radius, -radius, 0 );
		var floor = bsp.DropToHumanHull( origin, mins, npc is SittingScientist );
		var end = floor ?? origin + Vector3.Down * 256;
		foreach ( var box in PushableBounds( bsp ) )
		{
			if ( origin.x + radius <= box.Mins.x || origin.x - radius >= box.Maxs.x
				|| origin.y + radius <= box.Mins.y || origin.y - radius >= box.Maxs.y
				|| origin.z + npc.Definition.Height <= box.Mins.z || end.z > box.Maxs.z ) continue;

			// DROP_TO_FLOOR leaves the authored origin alone if the hull starts in solid.
			if ( origin.z <= box.Maxs.z ) return origin;
			floor = end = origin.WithZ( box.Maxs.z );
		}
		return floor ?? origin;
	}

	private bool TrySpawnNpc( BspFile bsp, Entity entity )
	{
		if ( entity.ClassName == "monster_tripmine" ) return TrySpawnTripmine( entity );
		var path = $"mount://{Host.Ident}/entities/npcs/{entity.ClassName}.prefab";
		if ( Host.GetByPath( path ) is not NpcPrefabLoader ) return false;

		var prefab = PrefabFile.Load( path );
		var go = GameObject.Clone( prefab, new Transform( entity.Origin, entity.Rotation ), startEnabled: false );
		go.Name = EntityName( entity );
		if ( go.GetComponent<Npc>( true ) is { } npc )
		{
			if ( npc is Personnel or GMan )
			{
				npc.HoldMapPosition();
				if ( npc is Personnel person ) person.PreDisaster = (entity.SpawnFlags & 256) != 0;
				go.WorldPosition = PlacePerson( bsp, entity.Origin, npc );
				if ( npc is SittingScientist seated ) seated.PlacedOnMapHull = true;
			}
			if ( (entity.SpawnFlags & 4) != 0 && npc is not ConditionZeroDeletedScenes.CampaignGunship ) MonsterClip.Restrict( go );
			npc.FadeCorpse = (entity.SpawnFlags & 512) != 0;
			npc.Body = entity.GetInt( "body" );
			npc.Skin = entity.GetInt( "skin" );
			if ( npc.Definition?.UsesSkillHealth != true && entity.GetFloat( "health" ) > 0 ) npc.Health = entity.GetFloat( "health" );
			if ( entity.ClassName is "monster_generic" or "monster_furniture"
				&& LoadMountedModel( entity.GetString( "model" ) ) is { IsError: false } model )
			{
				npc.ModelPath = model.ResourcePath;
				npc.Renderer.Model = model;
			}
			RegisterMonster( go, entity, npc.Renderer, npc );
			npc.ConfigureMapEntity( entity );
			npc.ApplyMapProperties( entity );
			npc.ApplyMapModel( entity );
		}
		else if ( go.GetComponent<ConditionZeroDeletedScenes.CampaignRepel>( true ) is { } rappel )
		{
			rappel.ApplyMapProperties( entity );
			RegisterTarget( entity, rappel );
		}
		else if ( go.GetComponent<ConditionZeroDeletedScenes.DeadCampaignCivilian>( true ) is { } corpse )
		{
			corpse.ApplyMapProperties( entity );
			if ( LoadMountedModel( entity.GetString( "model" ) ) is { IsError: false } model )
			{
				corpse.ModelPath = model.ResourcePath;
				corpse.Renderer.Model = model;
			}
			RegisterMonster( go, entity, corpse.Renderer, null );
		}
		else
		{
			go.GetComponent<PosedCorpse>( true )?.ConfigureMapEntity( entity );
			go.GetComponent<GruntRepel>( true )?.ApplyMapProperties( entity );
			if ( !string.IsNullOrEmpty( entity.TargetName ) )
			{
				var marker = go.AddComponent<Relay>();
				marker.TargetName = entity.TargetName;
				RegisterTarget( entity, marker, null, null, null, nameof( MapEntity.Kill ) );
			}
		}
		go.Enabled = true;
		return true;
	}

	private bool TrySpawnTripmine( Entity entity )
	{
		var campaign = Host is ConditionZeroDeletedScenesMount;
		if ( !campaign && Host.GetByPath( $"mount://{Host.Ident}/entities/items/weapon_tripmine.prefab" ) is not WeaponPickupLoader ) return false;
		var transform = new Transform( entity.Origin, entity.Rotation );
		var mine = campaign ? PlacedCharge.CreateMine<ConditionZeroDeletedScenes.CampaignTripmine>( transform, Host )
			: PlacedCharge.CreateMine( transform, Host );
		if ( !mine.IsValid() ) return false;
		var go = mine.GameObject;
		go.Name = EntityName( entity );
		if ( campaign ) go.NetworkMode = NetworkMode.Object;
		if ( (entity.SpawnFlags & 1) != 0 ) mine.MineArmTime = 1;
		mine.FindMineSupport = true;
		if ( campaign || !string.IsNullOrEmpty( entity.TargetName ) )
		{
			if ( !string.IsNullOrEmpty( entity.TargetName ) )
			{
				var marker = go.AddComponent<Relay>();
				marker.TargetName = entity.TargetName;
				RegisterTarget( entity, marker, null, null, null, nameof( MapEntity.Kill ) );
			}
		}
		go.Enabled = true;
		return true;
	}

	private void SpawnMonster( GameObject go, Entity entity )
	{
		var model = LoadMountedModel( MonsterModel( entity ) );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;

		ApplyBody( renderer, entity );

		RegisterMonster( go, entity, renderer, null );
	}

	private void RegisterMonster( GameObject go, Entity entity, SkinnedModelRenderer renderer, Npc npc )
	{
		var monster = npc?.AddMapActor() ?? go.AddComponent<Monster>();
		monster.SourceClass = entity.ClassName;
		monster.Npc = npc;
		monster.TargetName = entity.TargetName;
		monster.ApplyTriggerProperties( entity );
		monster.Renderer = renderer;
		if ( npc is null ) monster.IdleSequence = MonsterIdle( entity );

		RegisterTarget( entity, monster );
	}

	internal Model LoadMountedModel( string relativePath )
	{
		if ( string.IsNullOrEmpty( relativePath ) )
			return null;

		var mountPath = Host.FindMountPath( relativePath );
		if ( mountPath is null )
			return null;

		return Model.Load( $"mount://{Host.Ident}/{mountPath}.vmdl" );
	}

	/// <summary>
	/// GoldSrc packs every bodygroup choice into a single "body" integer: each part reads
	/// (body / base) % count, where base is the product of the counts before it.
	///
	/// A scientist's -1 means "pick a head, any head", and head 2 is Luther, who gets his own skin
	/// so his hands match his face.
	/// </summary>
	internal static void ApplyBody( SkinnedModelRenderer renderer, Entity entity )
	{
		const int ScientistHeads = 4;
		const int HeadLuther = 2;

		var body = entity.GetInt( "body" );
		var skin = entity.GetInt( "skin" );

		if ( entity.ClassName is "monster_scientist" or "monster_sitting_scientist" )
		{
			if ( body < 0 )
				body = Random.Shared.Next( ScientistHeads );

			if ( body == HeadLuther )
				skin = 1;
		}

		var parts = renderer.Model?.Parts.All;
		if ( parts is not null )
		{
			var b = 1;

			foreach ( var part in parts )
			{
				var count = part.Choices.Count;
				if ( count <= 0 )
					continue;

				renderer.SetBodyGroup( part.Name, body / b % count );
				b *= count;
			}
		}

		if ( skin > 0 )
			renderer.MaterialGroup = $"Skin {skin}";
	}

	private void SpawnScriptedSequence( GameObject go, Entity entity )
	{
		var script = go.AddComponent<ScriptedSequence>();
		script.TargetName = entity.TargetName;
		script.MoveTo = entity.GetInt( "m_fMoveTo" );
		script.RemoveOnFinish = (entity.SpawnFlags & 4) == 0;
		script.IdleSequence = entity.GetString( "m_iszIdle" );
		script.SearchRadius = entity.GetFloat( "m_flRadius" );
		script.ActorName = entity.GetString( "m_iszEntity" );
		script.PlaySequence = entity.GetString( "m_iszPlay" );

		RegisterTarget( entity, script );
		WireTrigger( entity, script );

		// Possession waits for the deferred pass, because the monster can appear later in the lump.
		_wiring.Add( () => Possess( entity, script ) );
	}

	private void Possess( Entity entity, ScriptedSequence script )
	{
		const int MoveInstant = 4;

		var idle = script.IdleSequence;
		if ( string.IsNullOrEmpty( idle ) ) return;

		var actor = script.FindActor();
		if ( !actor.IsValid() )
			return;

		script.Actor = actor;

		if ( script.MoveTo == MoveInstant )
		{
			if ( actor.Npc.IsValid() ) actor.Npc.HoldMapPosition();
			actor.WorldPosition = entity.Origin;
			actor.WorldRotation = Rotation.FromYaw( entity.Angles.yaw );
		}

		// Only the property is set - the component plays it itself once the scene starts, which is
		// also the point at which the model is actually ready to be posed.
		if ( actor.Npc.IsValid() ) actor.Npc.ScriptedIdle = idle;
		else actor.IdleSequence = idle;
	}
}

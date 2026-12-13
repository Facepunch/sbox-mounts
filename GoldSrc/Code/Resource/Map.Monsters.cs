using GoldSrc.Bsp;

namespace GoldSrc.Maps;

/// <summary>
/// Monsters and the scripted_sequences that pose them.
/// </summary>
partial class MapBuilder
{
	internal Monster SpawnMonster( GameObject go, Entity entity, string modelPath, int body, int skin )
	{
		var model = LoadMountedModel( modelPath );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;

		ApplyBody( renderer, body, skin );

		var actor = go.AddComponent<Monster>();
		RegisterMonster( actor, entity, renderer );
		return actor;
	}

	internal void RegisterMonster( Monster monster, Entity entity, SkinnedModelRenderer renderer )
	{
		monster.SourceClass = entity.ClassName;
		monster.TargetName = entity.TargetName;
		monster.Renderer = renderer;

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
	/// </summary>
	internal static void ApplyBody( SkinnedModelRenderer renderer, Entity entity ) =>
		ApplyBody( renderer, entity.GetInt( "body" ), entity.GetInt( "skin" ) );

	private static void ApplyBody( SkinnedModelRenderer renderer, int body, int skin )
	{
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
		script.LeaveCorpse = (entity.SpawnFlags & 8) != 0;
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

		var actor = script.FindActor( spawning: true );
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
		var hold = entity.ClassName == "scripted_sequence" && idle == script.PlaySequence;
		if ( actor.Npc.IsValid() )
		{
			actor.Npc.ScriptedIdle = idle;
			actor.Npc.HoldIdleFrame = hold;
		}
		else
		{
			actor.IdleSequence = idle;
			actor.HoldIdleFrame = hold;
		}
	}
}

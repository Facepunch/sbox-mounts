namespace Quake;

partial class MapBuilder
{
	private bool TrySpawnCopperEntity( BSP.Entity entity, GameObject world )
	{
		switch ( entity.TypeName )
		{
			case "target_lock":
				AddCopperLock( world, entity );
				return true;
			case "target_state":
				AddCopperState( world, entity );
				return true;
			case "target_changelevel":
				if ( entity.GetString( "map" ) is { Length: > 0 } nextLevel
					&& Host.AssetPath( PakDir, $"maps/{nextLevel}.bsp", "scene" ) is { } exitPath )
				{
					var exitObject = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
					var levelExit = exitObject.AddComponent<LevelExit>();
					levelExit.Destination = exitPath;
					levelExit.Transition = transition;
					levelExit.Immediate = !deathmatch && (entity.SpawnFlags & 1) != 0;
					levelExit.IntermissionText = MapMessage( entity )?.Replace( "\\n", "\n" );
					RegisterInput( entity.TargetName, levelExit, nameof( levelExit.Activate ) );
					RegisterRemoval( entity.TargetName, levelExit );
				}
				return true;

			case "target_setskill":
				var skillTarget = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
				AddSkillGate( skillTarget, entity );
				return true;
			case "trigger_relay":
				AddCopperRelay( world, entity );
				return true;
			case "trigger_counter":
				AddCopperCounter( world, entity );
				return true;
			case "target_playercount":
				AddCopperPlayerCount( world, entity );
				return true;
			case "trigger_hurt_box":
				var hurtBox = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
				var hurtField = hurtBox.AddComponent<BoxCollider>();
				hurtField.Scale = entity.GetVector( "mangle" );
				hurtField.IsTrigger = true;
				AddCopperHurt( hurtBox, entity );
				return true;
			case "trigger_once_box" or "trigger_multiple_box":
				var triggerBox = new GameObject( world, true, entity.TargetName ?? entity.TypeName ) { WorldPosition = entity.Position };
				var field = triggerBox.AddComponent<BoxCollider>();
				field.Scale = entity.GetVector( "mangle" );
				field.IsTrigger = entity.GetFloat( "health" ) <= 0;
				if ( field.IsTrigger && (entity.SpawnFlags & 1) != 0 ) field.Enabled = false;
				AddMapTrigger( triggerBox, entity );
				return true;
			case "trigger_timer":
				AddCopperTimer( world, entity );
				return true;
			case "ambient_sound":
				if ( entity.GetString( "noise" ) is { Length: > 0 } ambientFile )
					AddCopperAmbience( entity, $"sound/{ambientFile}", 1 );
				return true;
			case "target_sound":
				AddCopperSound( world, entity );
				return true;
			case "target_explosion" or "target_telefog":
				AddCopperEffect( world, entity );
				return true;
			case "item_backpack":
				AddCopperBackpack( world, entity );
				return true;
			case "item_armor1" or "item_armor2" or "item_armorInv":
				AddCopperArmor( world, entity );
				return true;
			case "item_health":
				AddCopperHealth( world, entity );
				return true;
			default:
				return false;
		}
	}
}

using System;
using Sandbox.Npcs;

namespace Source1.Hl2;

public sealed partial class Mount
{
	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		var classname = entity.Get( "classname", "" );
		if ( !classname.StartsWith( "npc_", StringComparison.OrdinalIgnoreCase ) ) return null;

		// SF_NPC_TEMPLATE belongs to an npc_maker, not the initial population.
		var flags = entity.Integer( "spawnflags" );
		if ( (flags & (1 << 11)) != 0 ) return null;

		var model = entity.Get( "model", "" ).ToLowerInvariant();
		var equipment = entity.Get( "additionalequipment", "" ).ToLowerInvariant();
		var name = classname[4..].ToLowerInvariant() switch
		{
			"combine_s" when model == "models/combine_super_soldier.mdl" => "combine_elite",
			"combine_s" when model == "models/combine_soldier_prisonguard.mdl" => "prison_guard",
			"combine_s" => "combine_soldier",
			"metropolice" => equipment == "weapon_stunstick" ? "metrocop_stunstick" : "metrocop",
			"citizen" when (flags & (1 << 17)) != 0 => "rebel_medic",
			"citizen" when entity.Integer( "citizentype" ) == 3 || equipment.StartsWith( "weapon_" ) => "rebel",
			"monk" => "grigori",
			"cscanner" => "scanner",
			"clawscanner" => "shield_scanner",
			"combinedropship" => "dropship",
			"combinegunship" => "gunship",
			"antlionguard" => "antlion_guard",
			"antlion" when (flags & (1 << 18)) != 0 => "antlion_worker",
			"fastzombie" => "fast_zombie",
			"poisonzombie" => "poison_zombie",
			"headcrab_fast" => "fast_headcrab",
			"headcrab_black" or "headcrab_poison" => "poison_headcrab",
			var other => other
		};

		if ( Entities.Find( Ident, name ) is not { Kind: EntityKind.Npc } definition || GetByPath( definition.Path ) is null ) return null;
		if ( bsp.IsSkyboxEntity( entity, e => e.Angles ) ) return null;
		var prefab = GameObject.GetPrefab( definition.Path );
		if ( !prefab.IsValid() || !prefab.GetComponent<BaseNpc>( true ).IsValid() ) return null;

		var instance = prefab.Clone( new CloneConfig
		{
			Parent = world.Scene,
			Transform = new Transform( entity.Vector( "origin" ), Rotation.From( entity.Angles ) ),
			StartEnabled = false
		} );
		instance.NetworkMode = NetworkMode.Object;
		instance.Name = entity.Get( "targetname", classname );
		var npc = instance.GetComponent<BaseNpc>( true );
		if ( npc is Metrocop cop )
		{
			cop.Manhacks = entity.Integer( "manhacks" );
			// Before Gordon becomes a criminal, Civil Protection is neutral to him and the civilians.
			if ( bsp.Entities.Any( e => e.Get( "globalstate" ) == "gordon_precriminal" && e.Integer( "initialstate" ) == 1 && (e.Integer( "spawnflags" ) & 1) != 0 ) )
				cop.Faction = "neutral";
		}

		if ( npc is CombatNpc soldier ) Equip( soldier, equipment );
		if ( instance.GetComponent<SpawnChoice>( true ) is { } choice )
			ChooseCitizen( choice, npc, model, flags );

		instance.Enabled = true;
		return npc;
	}

	static void ChooseCitizen( SpawnChoice choice, BaseNpc npc, string model, int flags )
	{
		if ( (flags & (1 << 22)) != 0 ) choice.ModelChoices.RemoveAll( x => !x.Contains( "/male_" ) );
		else if ( (flags & (1 << 23)) != 0 ) choice.ModelChoices.RemoveAll( x => !x.Contains( "/female_" ) );
		else if ( (flags & (1 << 18)) == 0 && choice.ModelChoices.Contains( model ) )
		{
			// Persist the authored head on the model itself so the scene loads it from the outset.
			npc.Renderer.GetComponent<MountedModel>( true ).ModelPath = model;
			choice.ModelChoices.Clear();
		}
	}

	void Equip( CombatNpc npc, string equipment )
	{
		// CAI_BaseNPC uses "0" for explicitly unarmed actors.
		if ( equipment == "0" )
		{
			npc.Weapon?.GameObject.DestroyImmediate();
			npc.Weapon = null;
			return;
		}

		if ( !equipment.StartsWith( "weapon_", StringComparison.Ordinal ) ) return;
		var name = equipment == "weapon_smg1" ? "smg" : equipment[7..];
		if ( Entities.Find( Ident, name ) is { Kind: EntityKind.Weapon } weapon && GetByPath( weapon.Path ) is not null )
			npc.ArmWith( GameObject.GetPrefab( weapon.Path ) );
	}
}

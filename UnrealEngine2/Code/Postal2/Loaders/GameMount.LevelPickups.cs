using Sandbox;
using System.Collections.Generic;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	Dictionary<string, (string Path, float Scale)> mapPickups;
	Dictionary<string, Npcs.MapPawn> mapPawns;
	internal Npcs.PopulationBalance CrowdBalance, TunerBalance;

	private protected override void AddLevelGameplay( Stream stream, UnrealPackage package, UnrealLevel level, string owner )
	{
		var population = new Npcs.MapPopulation( ReadBalance( stream, package, level ) );
		var protests = new ProtestLayout();
		var classPaths = new Dictionary<int, string>();
		foreach ( int id in level.Actors )
		{
			if ( id == 0 ) continue;
			var actor = package.Exports[id - 1];
			switch ( package.ClassName( actor ) )
			{
				case "ProtestorInfo": protests.ReadGroup( this, stream, package, actor, owner ); continue;
				case "LoopPoint": protests.ReadPoint( stream, package, actor ); continue;
				case "DoorMover": AddDoor( stream, package, actor, owner ); continue;
				case "PropBreakable":
				case "AWPropBreakable":
				case "PLPropBreakable": AddBreakable( stream, package, actor, owner, default ); continue;
				case "Window": AddBreakable( stream, package, actor, owner, window, glass: true ); continue;
				case "Bottle": AddBreakable( stream, package, actor, owner, bottle, glass: true ); continue;
			}
			if ( !classPaths.TryGetValue( actor.Class, out var key ) )
				classPaths.Add( actor.Class, key = package.ObjectPath( actor.Class, owner ) );
			if ( mapPawns.TryGetValue( key, out var pawn ) )
			{
				AddPawn( stream, package, actor, owner, pawn, population, protests );
				continue;
			}
			if ( !mapPickups.TryGetValue( key, out var pickup ) ) continue;
			bool transferOnly = false, robberyOnly = false;
			int? ammo = null, multiplayerAmmo = null, rounds = null, multiplayerRounds = null;
			float? amount = null;
			var placed = new UnrealPlacedActor( stream, package, actor, pickup.Scale, (reader, tag) =>
			{
				switch ( tag.Name )
				{
					case "bForTransferOnly": transferOnly = tag.BoolValue; break;
					case "bForRobberyOnly": robberyOnly = tag.BoolValue; break;
					case "AmountToAdd" when tag.Type == 4: amount = reader.ReadSingle(); break;
					case "AmmoAmount": rounds = reader.ReadInt32(); break;
					case "MPAmmoAmount": multiplayerRounds = reader.ReadInt32(); break;
					case "AmmoGiveCount": ammo = reader.ReadInt32(); break;
					case "MPAmmoGiveCount": multiplayerAmmo = reader.ReadInt32(); break;
				}
			} );
			if ( placed.Hidden || transferOnly || robberyOnly ) continue;
			var prefab = GameObject.GetPrefab( pickup.Path );
			if ( !prefab.IsValid() ) continue;
			var position = placed.Location.WithY( -placed.Location.y ) * UnitsToInches;
			var transform = new Transform( position, placed.Rotation, placed.Scale );
			var obj = prefab.Clone( new CloneConfig( transform, startEnabled: false, name: package.Names[actor.Object.Name] ) );
			obj.NetworkMode = NetworkMode.Object;
			if ( obj.GetComponent<Weapons.Weapon>( true ) is { } weapon )
			{
				if ( ammo.HasValue ) weapon.StartingAmmo = ammo.Value;
				if ( multiplayerAmmo.HasValue ) weapon.MultiplayerPickupAmmo = multiplayerAmmo.Value;
			}
			if ( obj.GetComponent<AmmoPickup>( true ) is { } box )
			{
				if ( rounds.HasValue ) box.Amount = rounds.Value;
				if ( multiplayerRounds.HasValue ) box.MultiplayerAmount = multiplayerRounds.Value;
			}
			if ( amount.HasValue && obj.GetComponent<MoneyPickup>( true ) is { } money ) money.Amount = amount.Value;
			if ( obj.GetComponent<Rigidbody>( true ) is { } body ) body.StartAsleep = true;
			obj.Enabled = true;
		}
		protests.Connect();
	}
}

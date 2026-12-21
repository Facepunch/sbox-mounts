using Sandbox;
using System;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;
using UnrealEngine2.Postal2.Npcs;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	internal PawnCatalog.Chameleon Appearances;
	internal MeshVariant[] BodyVariants = [];

	PopulationBalance ReadBalance( Stream stream, UnrealPackage package, UnrealLevel level )
	{
		var balance = CrowdBalance;
		foreach ( int id in level.Actors )
		{
			if ( id == 0 ) continue;
			var actor = package.Exports[id - 1];
			if ( package.ClassName( actor ) != "ChameleonTuner" ) continue;
			balance = TunerBalance;
			using var reader = new ExportReader( stream, package, actor );
			reader.ReadActorHeader( actor );
			while ( reader.ReadTag( out var tag ) )
			{
				if ( tag.Name == "Balance" ) balance.Read( reader, tag );
				stream.Position = tag.End;
			}
		}
		return balance;
	}

	void AddPawn( Stream stream, UnrealPackage package, UnrealPackage.Export actor, string owner, MapPawn pawn, MapPopulation population, ProtestLayout protests )
	{
		bool active = true;
		string pawnTag = null;
		PawnCatalog.Accessory[] accessories = null;
		char presetGender = pawn.Defaults.Female ? 'F' : 'M', presetRace = pawn.Defaults.Race;
		float? health = null;
		string[] bodyChoices = null, headChoices = null;
		byte? gender = null;
		string model = null, headModel = null, headSkin = null;
		var placed = new UnrealPlacedActor( stream, package, actor, pawn.Scale, (reader, tag) =>
		{
			switch ( tag.Name )
			{
				case "Boltons": accessories = PawnCatalog.ReadAccessory( stream, reader, tag, accessories ?? pawn.Defaults.Accessories, () => ModelPath( reader.ReadIndex() ), () => SkinPath( reader.ReadIndex() ) ); break;
				case "Tag": pawnTag = reader.ReadObjectName(); break;
				case "bIsFemale": presetGender = tag.BoolValue ? 'F' : 'M'; break;
				case "bIsBlack" when tag.BoolValue: presetRace = 'B'; break;
				case "bIsMexican" when tag.BoolValue: presetRace = 'M'; break;
				case "bIsAsian" when tag.BoolValue: presetRace = 'A'; break;
				case "bIsHindu" when tag.BoolValue: presetRace = 'H'; break;
				case "bIsFanatic" when tag.BoolValue: presetRace = 'F'; break;
				case "Group": active = OpeningDayGroup( reader.ReadObjectName() ); break;
				case "ChameleonSkins": bodyChoices = reader.ReadArray( tag, reader.ReadObjectName ); break;
				case "ChamelHeadSkins": headChoices = reader.ReadArray( tag, reader.ReadObjectName ); break;
				case "HealthMax": health = reader.ReadSingle(); break;
				case "ChameleonGender": gender = reader.ReadByte(); break;
				case "Mesh": model = ModelPath( reader.ReadIndex() ); break;
				case "HeadMesh": headModel = ModelPath( reader.ReadIndex() ); break;
				case "HeadSkin": headSkin = SkinPath( reader.ReadIndex() ); break;
			}
		} );
		if ( !active || placed.Hidden || pawn.Scale <= 0 ) return;
		var skins = placed.Skins.Length == 0 ? null : Array.ConvertAll( placed.Skins, SkinPath );
		var set = pawn.Appearances;
		if ( bodyChoices is not null || headChoices is not null )
			set = Appearances.Choices( pawn.Defaults with { BodyChoices = bodyChoices ?? pawn.Defaults.BodyChoices,
				HeadChoices = headChoices ?? pawn.Defaults.HeadChoices, Skins = skins ?? pawn.Defaults.Skins,
				Model = model ?? pawn.Defaults.Model, Head = headModel ?? pawn.Defaults.Head, HeadSkin = headSkin ?? pawn.Defaults.HeadSkin } ) ?? set;
		var setup = pawn.Setup;
		AppearancePart head = null;
		if ( headSkin is not null )
		{
			headModel ??= Appearances.FindMesh( pawn.Defaults.HeadPackages, headSkin ) ?? pawn.Head;
			if ( headModel is not null ) head = new( headSkin, headModel );
		}
		if ( set is not null )
		{
			AppearancePart body = null;
			if ( skins?.FirstOrDefault() is { } fixedSkin && !PawnCatalog.Chameleon.IsPlaceholder( fixedSkin ) )
				body = new( fixedSkin, model ?? set.Bodies.FirstOrDefault( b => b.Skin.Equals( fixedSkin, StringComparison.OrdinalIgnoreCase ) )?.Model ?? pawn.Defaults.Model ?? pawn.Model );
			if ( body is null && model is not null && pawn.Defaults.Skins?.FirstOrDefault() is { } classSkin && !PawnCatalog.Chameleon.IsPlaceholder( classSkin ) )
				body = new( classSkin, model );
			var chooseModel = body is null && (pawn.Defaults.Skins is not { Length: > 0 } || PawnCatalog.Chameleon.IsPlaceholder( pawn.Defaults.Skins[0] ));
			(body, head) = population.Pick( set, body, head, gender, presetGender, presetRace );
			model = body.Model;
			if ( skins is not { Length: > 0 } ) skins = pawn.Defaults.Skins is { Length: > 0 } inherited ? [.. inherited] : new string[1];
			skins[0] = body.Skin;
			if ( pawn.Appearances is { } profiles )
			{
				char voiceGender = head?.Gender is 'M' or 'F' ? head.Gender : body.Gender != default ? body.Gender : presetGender;
				char voiceRace = head?.Gender is 'M' or 'F' ? head.Race : body.Race != default ? body.Race : presetRace;
				setup = profiles.FindSetup( model, voiceGender, voiceRace ) ?? setup;
			}
			if ( chooseModel && !pawn.Defaults.NoChamelBoltons ) model = population.VariantModel( model, BodyVariants );
		}
		GameObject obj;
		if ( accessories is not null || model is not null || skins is not null || head is not null || headModel is not null )
			obj = setup.Create( skins, head, model, headModel, accessories );
		else
			obj = GameObject.GetPrefab( pawn.Path )?.Clone( new CloneConfig( Transform.Zero, startEnabled: false ) );
		if ( !obj.IsValid() ) return;
		obj.Name = package.Names[actor.Object.Name];
		var scale = placed.Scale / pawn.Scale;
		var position = placed.Location.WithY( -placed.Location.y ) * UnitsToInches;
		// Unreal places the pawn by its cylinder center. The prefab origin is at its feet.
		if ( obj.GetComponent<NavMeshAgent>( true ) is { } agent ) position.z -= agent.Height * 0.5f * scale.z;
		obj.WorldTransform = new Transform( position, placed.Rotation, scale );
		if ( health is > 0 && obj.GetComponent<MountedPawn>( true ) is { } npc )
			npc.MaxHealth = npc.Health = health.Value;
		protests.AddPawn( pawnTag, obj.GetComponent<MountedPawn>( true ) );
		obj.Enabled = true;

		string ModelPath( int id ) => id == 0 ? null : $"models/{package.ObjectPath( id, owner )}.vmdl";
		string SkinPath( int id ) => id == 0 ? null : MaterialPath( package.ClassName( id ), package.ObjectPath( id, owner ) ) + ".vmat";
	}
}

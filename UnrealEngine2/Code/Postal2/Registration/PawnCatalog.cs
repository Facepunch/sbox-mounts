using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed partial class PawnCatalog
{
	sealed record Entry( string Owner, string File, UnrealPackage Package, UnrealPackage.Export Export, string Parent );
	sealed record Defaults
	{
		public string Model, HeadClass, Head, HeadSkin, CoreAnimation, HeadBone = "MALE01 head";
		public Vector3 HeadOffset, HeadScale = Vector3.One;
		public string Idle = "stand", Walk = "walk", Run = "run", Death = "Die";
		public bool IntegratedHead;
		public byte DrawType;
		public string StaticModel, BoltModel;
		public Vector3 PrePivot;
		public Rotation? RelativeRotation;
		public PawnPrefab.Attachment[] Boltons;
		public string[] Skins, BodyChoices, HeadChoices, BodyPackages, HeadPackages;
		public float Speed, WalkingPct, Health, Radius, Height, Scale = 1, WalkRate = 1, RunRate = 2.5f;
	}

	readonly Dictionary<string, Entry> entries = new( StringComparer.OrdinalIgnoreCase );

	internal void Index( string owner, string file, UnrealPackage package )
	{
		foreach ( var export in package.Exports )
		{
			if ( export.Class != 0 || export.Super == 0 ) continue;
			var name = package.Names[export.Object.Name];
			entries.Add( $"{owner}/{name}", new( owner, file, package, export, package.ObjectPath( export.Super, owner ) ) );
		}
	}

	internal void Register( MountContext context, BaseFileSystem files, GameMount mount )
	{
		var appearances = new Chameleon( mount );
		var resolved = new Dictionary<string, Defaults>( StringComparer.OrdinalIgnoreCase );
		foreach ( var key in entries.Keys )
		{
			var family = Family( key );
			if ( family is null ) continue;
			bool person = family == "BasePeople/PersonPawn";
			var data = Resolve( key );
			string[] headSkins = null;
			bool staticHead = false;
			var headRotation = Rotation.From( 0, 90, 90 );
			if ( person && data.HeadClass is not null && entries.ContainsKey( data.HeadClass ) && Resolve( data.HeadClass ) is { DrawType: 8, StaticModel: not null } rigid )
			{
				staticHead = true;
				headRotation = rigid.RelativeRotation ?? headRotation;
				data = data with { Head = rigid.StaticModel, HeadOffset = data.HeadOffset - headRotation * (rigid.PrePivot * data.HeadScale) };
			}
			if ( person && !staticHead && !data.IntegratedHead && (data.Head is null || data.HeadSkin is null) )
			{
				if ( appearances.Resolve( data ) is { } appearance ) data = appearance;
				else if ( data.HeadClass is not null && entries.ContainsKey( data.HeadClass ) && Resolve( data.HeadClass ) is { Model: not null, Skins.Length: > 0 } head )
				{
					data = data with { Head = head.Model };
					headSkins = head.Skins;
				}
				else continue;
			}
			var name = key[(key.LastIndexOf( '/' ) + 1)..];
			if ( data.Model is null || (data.Walk is not null && (data.Speed <= 0 || data.WalkingPct <= 0 || data.Radius <= 0 || data.Height <= 0)) ) continue;
			var title = name.EndsWith( "Pawn" ) ? name[..^4] : name;
			var id = person ? key : name;
			var graph = $"animations/npcs/{id}.ag";
			var walk = data.Speed * data.WalkingPct;
			context.Add( ResourceType.AnimationGraph, graph, new LocomotionGraph( data.Model, walk, data.Speed,
				data.Idle, data.Walk, data.Run, data.WalkRate, data.RunRate, data.CoreAnimation ) );
			string death = null;
			if ( data.Death is not null )
			{
				death = $"animations/npcs/{id}_death.ag";
				context.Add( ResourceType.AnimationGraph, death, new DeathGraph( data.Model, data.Death, data.CoreAnimation ) );
			}
			var prefab = new PawnPrefab( title, data.Model, data.Skins, graph, death, data.Health, data.Radius,
				data.Height, walk, data.Speed, data.Scale, data.Idle, data.Head, headSkins ?? [data.HeadSkin], data.Walk is null, data.HeadBone, new Transform( data.HeadOffset, headRotation, data.HeadScale ), staticHead, data.BoltModel, data.Boltons );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{id}.prefab", prefab );
		}

		string Family( string key )
		{
			while ( entries.TryGetValue( key, out var entry ) )
			{
				if ( key is "BasePeople/Dude" or "AWPStuff/CatRocketPawn" or "People/CatGrenadePawn"
					or "AWPStuff/AWPDoghousePawn" or "PLPawns/MutantDoghousePawn" ) break;
				if ( entry.Parent is "BasePeople/PersonPawn" or "Postal2Game/AnimalPawn" ) return entry.Parent;
				key = entry.Parent;
			}
			return null;
		}

		Defaults Resolve( string key )
		{
			if ( resolved.TryGetValue( key, out var result ) ) return result;
			var (owner, file, package, export, parent) = entries[key];
			var data = parent != "Engine/Actor" && entries.ContainsKey( parent ) ? Resolve( parent ) with { } : new Defaults();
			switch ( key )
			{
				case "People/CatPawn": data.Death = "death"; break;
				case "PLPawns/LabMonkey": data.Death = "death1"; break;
				case "Postal2Game/P2MoCapPawn":
					data.Death = "s_fall_fore_inplace";
					data.Idle = "s_base1"; data.Walk = "s_walk1"; data.Run = "s_run1a"; data.RunRate = 1;
					break;
				case "Postal2Holidays/GaryGhost":
					data.Run = "s_run2"; data.Death = null; // The ghost disappears without leaving a body.
					break;
				case "PLPawns/ObeseBitch":
					data.Idle = "fatbitch_idle"; data.Walk = "fatbitch_walk"; data.Run = "fatbitch_run";
					data.HeadBone = "Bip001 Head"; data.Death = "Dead";
					break;
				case "PLPawns/MonsterBitch":
					data.IntegratedHead = true;
					data.Idle = "Idle"; data.Walk = null; data.Run = null; data.Death = "death";
					break;
				case "PLPawns/VendACurePawn":
				case "PLPawns/PartnerPawn_Pisstrap":
					data.IntegratedHead = true;
					data.Idle = "Idle1"; data.Walk = "Run"; data.Run = "Run"; data.Death = "Deactivate_Fall";
					break;
				case "PLPawns/BigMcWillis":
					data.Idle = "Idle1"; data.Walk = "Walk"; data.Run = "Walk"; data.Death = null;
					break;
				case "PLPawns/PLMikeJ":
					data.IntegratedHead = true;
					goto case "AWPawns/AWCowBossPawn";
				case "AWPawns/AWCowBossPawn":
					data.Death = "cb_die"; data.Idle = "cb_idle"; data.Walk = "cb_walk"; data.Run = "cb_charge"; data.RunRate = 1;
					break;
				case "PLPawns/RaptorPawn":
					data.Death = "raptor_die"; data.Idle = "raptor_idle1"; data.Walk = "raptor_walk"; data.Run = "raptor_run"; data.RunRate = 1;
					break;
				case "People/CowPawn": case "People/ElephantPawn":
					data.Idle = "idle"; data.Run = "charge"; data.RunRate = 1;
					data.WalkRate = key == "People/CowPawn" ? 2.25f : 1;
					break;
				case "AWPawns/AWCowPawn":
					data.Idle = "stand"; data.Run = "run"; data.WalkRate = 1;
					break;
			}
			using var stream = files.OpenRead( file );
			using var reader = new ExportReader( stream, package, export );
			reader.SeekClassDefaults();
			while ( reader.ReadTag( out var tag ) )
			{
				switch ( tag.Name )
				{
					case "Mesh": data.Model = ReadModel(); break;
					case "CoreMeshAnim": data.CoreAnimation = ReadObject(); break;
					case "ChameleonSkins": data.BodyChoices = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ChamelHeadSkins": data.HeadChoices = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ChameleonMeshPkgs": data.BodyPackages = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ChamelHeadMeshPkgs": data.HeadPackages = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "DrawType": data.DrawType = reader.ReadByte(); break;
					case "StaticMesh": data.StaticModel = ReadModel(); break;
					case "RelativeRotation": data.RelativeRotation = ReadRotation(); break;
					case "PrePivot": data.PrePivot = ReadPosition(); break;
					case "BookcaseStaticMesh": data.BoltModel = ReadModel(); break;
					case "BookcaseBoltons": data.Boltons = reader.ReadArray( 1, () =>
					{
						var transform = new Transform( Vector3.Zero );
						string bone = null;
						while ( reader.ReadTag( tag, out var field ) )
						{
							switch ( field.Name )
							{
								case "Scale3D": transform.Scale = reader.ReadVector(); break;
								case "RelLoc": transform.Position = ReadPosition(); break;
								case "RelRot": transform.Rotation = ReadRotation(); break;
								case "BoneName": bone = reader.ReadObjectName(); break;
							}
							stream.Position = field.End;
						}
						return new PawnPrefab.Attachment( bone, transform );
					} ); break;
					case "HeadClass": data.HeadClass = ReadObject(); break;
					case "HeadMesh": data.Head = ReadModel(); break;
					case "HeadSkin": data.HeadSkin = ReadMaterial(); break;
					case "HeadScale": data.HeadScale = reader.ReadVector(); break;
					case "ADJUST_RELATIVE_HEAD_X": data.HeadOffset.x = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "ADJUST_RELATIVE_HEAD_Y": data.HeadOffset.y = -reader.ReadSingle() * Units.InchesPerUnit; break;
					case "ADJUST_RELATIVE_HEAD_Z": data.HeadOffset.z = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "Skins": data.Skins = reader.ReadArray( 1, ReadMaterial ); break;
					case "DrawScale": data.Scale = reader.ReadSingle(); break;
					case "GroundSpeed": data.Speed = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "WalkAnimRate": data.WalkRate = reader.ReadSingle(); break;
					case "RunAnimRate": data.RunRate = reader.ReadSingle(); break;
					case "WalkingPct": data.WalkingPct = reader.ReadSingle(); break;
					case "HealthMax": data.Health = reader.ReadSingle(); break;
					case "CollisionRadius": data.Radius = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "CollisionHeight": data.Height = reader.ReadSingle() * 2 * Units.InchesPerUnit; break;
				}
				stream.Position = tag.End;
			}
			return resolved[key] = data;

			Vector3 ReadPosition()
			{
				var v = reader.ReadVector() * Units.InchesPerUnit;
				return new( v.x, -v.y, v.z );
			}
			Rotation ReadRotation()
			{
				const float degrees = 360f / 65536;
				return Rotation.From( -reader.ReadInt32() * degrees, -reader.ReadInt32() * degrees, reader.ReadInt32() * degrees );
			}
			string ReadObject()
			{
				int id = reader.ReadIndex();
				return id == 0 ? null : package.ObjectPath( id, owner );
			}
			string ReadModel()
			{
				int id = reader.ReadIndex();
				return id == 0 ? null : $"models/{package.ObjectPath( id, owner )}.vmdl";
			}
			string ReadMaterial()
			{
				int id = reader.ReadIndex();
				return id == 0 ? null : Base.GameMount.MaterialPath( package.ClassName( id ), package.ObjectPath( id, owner ) ) + ".vmat";
			}
		}
	}
}

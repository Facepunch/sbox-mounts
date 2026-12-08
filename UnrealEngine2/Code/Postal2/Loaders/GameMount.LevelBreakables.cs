using Sandbox;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2;

public sealed partial class GameMount
{
	struct BreakableDefaults
	{
		public string Mesh, Sound, Effect;

		public void Read( ExportReader reader, PropertyTag tag, UnrealPackage package, string owner )
		{
			switch ( tag.Name )
			{
				case "StaticMesh": Mesh = ReadReference( reader, package, owner ); break;
				case "BreakEffectClass": Effect = ReadReference( reader, package, owner ); break;
				case "BreakingSound": Sound = ReadReference( reader, package, owner ); break;
			}
		}
	}

	static string ReadReference( ExportReader reader, UnrealPackage package, string owner )
	{
		int id = reader.ReadIndex();
		return id == 0 ? null : package.ObjectPath( id, owner );
	}
	BreakableDefaults window, bottle;

	void ReadWindowDefaults( Stream stream, UnrealPackage package )
	{
		window = Read( "Window", default );
		bottle = Read( "Bottle", window );

		BreakableDefaults Read( string name, BreakableDefaults defaults )
		{
			foreach ( var export in package.Exports )
			{
				if ( export.Class != 0 || package.Names[export.Object.Name] != name ) continue;
				using var reader = new ExportReader( stream, package, export );
				reader.SeekClassDefaults();
				while ( reader.ReadTag( out var tag ) )
				{
					defaults.Read( reader, tag, package, "FX" );
					stream.Position = tag.End;
				}
				break;
			}
			return defaults;
		}
	}

	void AddBreakable( Stream stream, UnrealPackage package, UnrealPackage.Export export, string owner, BreakableDefaults defaults, bool glass = false )
	{
		string broken = null;
		float health = 0, threshold = 0;
		bool triggerOnly = false, excludeDamage = false;
		string damageTag = null;
		var placed = new UnrealPlacedActor( stream, package, export, readExtra: (reader, tag) =>
		{
			switch ( tag.Name )
			{
				case "BrokenStaticMesh": broken = ReadReference( reader, package, owner ); break;
				case "Health": health = reader.ReadSingle(); break;
				case "DamageThreshold": threshold = reader.ReadSingle(); break;
				case "bBlockFilter": excludeDamage = tag.BoolValue; break;
				case "DamageFilter":
					damageTag = ReadReference( reader, package, owner ) switch
					{
						"BaseFX/ChainSawDamage" => "chainsaw",
						"BaseFX/KickingDamage" => "kick",
						var other => other
					};
					break;
				case "bTriggerControlled": triggerOnly = tag.BoolValue; break;
				default: defaults.Read( reader, tag, package, owner ); break;
			}
		} );
		if ( placed.Hidden || (placed.StaticMesh == 0 && defaults.Mesh is null) ) return;
		var obj = new GameObject( true, package.Names[export.Object.Name] ) { NetworkMode = NetworkMode.Object };
		var origin = placed.Location.WithY( -placed.Location.y ) * UnitsToInches;
		var pivot = placed.PrePivot * placed.Scale;
		obj.LocalTransform = new( origin - placed.Rotation * pivot.WithY( -pivot.y ) * UnitsToInches, placed.Rotation, placed.Scale );
		var model = AddPlacedMesh( obj, package, owner, placed, defaults.Mesh );
		if ( placed.Collides ) obj.AddComponent<ModelCollider>().Model = model;
		var prop = glass ? obj.AddComponent<MapWindow>() : obj.AddComponent<MapBreakable>();
		prop.DamageTag = damageTag;
		prop.ExcludeDamageTag = excludeDamage;
		prop.Health = health;
		prop.Threshold = threshold;
		prop.TriggerOnly = triggerOnly;
		if ( broken is not null ) prop.BrokenModel = Model.Load( AssetUri( package, "models", broken, "vmdl" ) );
		if ( defaults.Effect is not null ) prop.Effect = GameObject.GetPrefab( AssetUri( package, "effects", defaults.Effect, "prefab" ) );
		if ( defaults.Sound is not null ) prop.BreakSound = AssetUri( package, "sounds", defaults.Sound, "vsnd" );
	}
}

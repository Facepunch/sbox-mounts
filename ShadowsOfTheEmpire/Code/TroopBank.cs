using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

// One lazy bank per source section, shared by its menu loaders.
internal sealed class TroopBank
{
	readonly int section;
	readonly int[] slots;
	internal readonly LevelData.Rig[] Rigs;
	readonly Model[] previews;
	internal Model Bolt;
	internal Model[] Impacts;
	readonly List<Resource> resources = new();
	internal bool Retired { get; private set; }
	internal readonly record struct Settings( int Slot, float Hp, float Delay, float Sight, float Close, float Far );
	readonly Settings[] settings;

	TroopBank( int section, params int[] slots )
	{
		this.section = section;
		this.slots = slots;
		int count = section is 5 or 15 ? 1 : slots.Length;
		Rigs = new LevelData.Rig[count];
		previews = new Model[count];
		settings = new Settings[count];
	}

	void Add( MountContext context, string id, string title, int index = 0 ) =>
		context.Add( ResourceType.PrefabFile, $"entities/npcs/{id}", new Loader( this, index, title ) { Tags = { "npc" } } );

	internal static void Register( MountContext context )
	{
		var bank = new TroopBank( 4, 0, 4 );
		bank.Add( context, "snowtrooper", "Snowtrooper" );
		bank.Add( context, "wampa", "Wampa", 1 );
	}

	internal static void RegisterImperials( MountContext context )
	{
		var bank = new TroopBank( 22, 0, 2 );
		bank.Add( context, "imperial_commando", "Imperial Commando" );
		bank.Add( context, "stormtrooper", "Stormtrooper", 1 );
	}

	internal static void RegisterPalace( MountContext context )
	{
		var bank = new TroopBank( 26, 0, 1, 2 );
		bank.Add( context, "coruscant_guard", "Coruscant Guard" );
		bank.Add( context, "palace_droid", "Silver Palace Droid", 1 );
		bank.Add( context, "assassin_droid", "Assassin Droid", 2 );
	}

	internal LevelData.Walker Walker;
	internal static void RegisterWalker( MountContext context, int section ) =>
		new TroopBank( section ).Add( context, "echo_at_st", "AT-ST" );

	static Loader Resolve( string path )
	{
		var mount = Sandbox.Mounting.Directory.Get( "sote" );
		if ( string.IsNullOrEmpty( path ) || mount is not { IsMounted: true } || mount.GetByPath( path ) is not Loader loader ) return null;
		if ( loader.Bank.Retired ) return null;
		if ( loader.Bank.previews[loader.Index] == null && PrefabFile.Load( path ) == null ) return null;
		return loader;
	}

	internal static TroopBank Current( bool walker = false ) =>
		Resolve( walker ? "mount://sote/entities/npcs/echo_at_st.prefab" : "mount://sote/entities/npcs/snowtrooper.prefab" )?.Bank;

	// A standalone weapon needs the DATA04 Blst and Expl groups, not the NPC prefab.
	// Use the same bank whichever loads first. Publish both assets together.
	internal static TroopBank Projectiles()
	{
		const string path = "mount://sote/entities/npcs/snowtrooper.prefab";
		if ( Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount { IsMounted: true } mount ||
			mount.GetByPath( path ) is not Loader loader || loader.Bank.Retired ) return null;
		var bank = loader.Bank;
		if ( bank.Bolt != null ) return bank;
		try
		{
			using var data = mount.OpenData( "DATA04.DLL" );
			using var exe = mount.OpenData( "Shadows.exe" );
			var level = LevelData.Read( data );
			var staged = new List<Resource>();
			const string name = "sote/npcs/data4/shots";
			bank.BuildShots( level, new PcMeshes( level, new PcPictures( exe ), name, staged ), name );
			bank.resources.AddRange( staged );
			return bank;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cannot build DATA04 projectiles: {e.Message}" );
			return null;
		}
	}

	void BuildShots( LevelData level, PcMeshes meshes, string name )
	{
		var impacts = level.BuildImpacts( meshes, name );
		Bolt = level.BuildBolt( meshes, $"{name}/bolt" );
		Impacts = impacts;
	}

	internal static TroopBank ResolveTroop( string path, out LevelData.Rig rig )
	{
		var loader = Resolve( path );
		rig = loader?.Bank.Rigs[loader.Index];
		return loader?.Bank;
	}

	void Read( GameMount mount )
	{
		bool walker = section is 5 or 15;
		using var data = mount.OpenData( $"DATA{section:D2}.DLL" );
		using var exe = mount.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var pictures = new PcPictures( exe );
		string path = section == 5 ? "sote/echo_boss" : $"sote/npcs/data{section}";
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, pictures, path, staged );
		if ( walker )
			Walker = level.ReadWalker( null, meshes, $"{path}/rig", model => previews[0] = model, section == 15 ? 2 : 0 );
		else foreach ( var troop in level.ReadTroops() )
		{
			int k = Array.IndexOf( slots, troop.Index );
			if ( k < 0 ) continue;
			int kind = level.TroopKind( troop );
			bool beast = kind == 2;
			int expected = section == 26 && k > 0 ? k + 2 : section == 4 && k == 1 ? 2 : 0;
			if ( kind != expected || troop.ObjectPosition.z == -2000 )
				throw new System.IO.InvalidDataException( $"Unexpected DATA{section} troop {troop.Index}" );
			Rigs[k] = level.BuildRig( troop, pictures, meshes, $"{path}/rig{k}" );
			previews[k] = Rigs[k].Preview( meshes, $"{path}/preview{k}", level.ReadPose( troop ), false, beast );
			float Value( int field ) => level.ActorValue( troop, field );
			settings[k] = new( troop.Index, Value( 120 ), Value( 124 ), Value( 132 ), Value( 140 ), Value( 144 ) );
			if ( Rigs.All( x => x != null ) ) break;
		}
		if ( !walker && Rigs.Any( x => x == null ) ) throw new System.IO.InvalidDataException( $"Missing DATA{section} troop" );
		if ( section is 4 or 5 or 15 && Bolt == null ) BuildShots( level, meshes, path );
		resources.AddRange( staged );
	}

	void ClearRigs()
	{
		Array.Clear( Rigs );
		Array.Clear( previews );
		Walker = null;
	}

	sealed class Loader( TroopBank bank, int index, string title ) : ResourceLoader<GameMount>
	{
		internal TroopBank Bank => bank;
		internal int Index => index;
		PrefabFile prefab;
		protected override object Load()
		{
			if ( IsShutdown || bank.Retired ) return null;
			if ( prefab != null ) return prefab;
			if ( bank.previews[index] == null )
			{
				try { bank.Read( Host ); }
				catch ( Exception e )
				{
					bank.ClearRigs();
					Log.Warning( $"Cannot build {Path}: {e.Message}" );
					return null;
				}
			}
			var spec = bank.settings[index];
			bool beast = bank.section == 4 && index == 1;
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
			using ( builder.Scope() )
			{
				var obj = new GameObject( true, title );
				obj.Tags.Add( "npc" );
				if ( !beast ) obj.Tags.Add( bank.section == 26 ? "xizor" : "imperial" );
				obj.AddComponent<ModelRenderer>().Model = bank.previews[index];
				MenuPortrait.Frame( obj, bank.section is 5 or 15 ? -90 : bank.Rigs[index].Kind is 2 or 3 or 4 ? 90 : -135 );
				if ( bank.section is 5 or 15 )
				{
					var walker = obj.AddComponent<EchoWalker>();
					walker.Standalone = true;
				}
				else
				{
					var ai = obj.AddComponent<EchoCombat>();
					ai.Standalone = true;
					ai.DisplayName = title;
					ai.MenuPath = Path;
					ai.Beast = beast;
					ai.DroidKind = bank.Rigs[index].Kind is 3 or 4 ? bank.Rigs[index].Kind : 0;
					ai.BoltDamage = ai.DroidKind != 0 ? 10 : bank.section switch { 22 => 12, 26 => 15, _ => 10 };
					ai.ActorIndex = spec.Slot;
					ai.Health = ai.StartHealth = spec.Hp;
					ai.IdleDelay = spec.Delay;
					ai.SightSquared = spec.Sight;
					ai.CloseSquared = spec.Close;
					ai.FarSquared = spec.Far;
					ai.AddHull();
				}
			}
			return prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			if ( prefab != null ) PrefabBuilder.Destroy( prefab );
			prefab = null;
			bank.Retired = true;
			bank.ClearRigs();
			bank.Bolt = null;
			bank.Impacts = null;
			bank.resources.Clear();
			base.Shutdown();
		}
	}
}

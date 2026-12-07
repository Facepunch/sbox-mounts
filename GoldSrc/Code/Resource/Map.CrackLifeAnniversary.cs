using GoldSrc.Bsp;
using GoldSrc.CrackLifeAnniversary;
using GoldSrc.HalfLife;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private bool SpawnAnniversaryPointEntity( Entity entity )
	{
		switch ( entity.ClassName )
		{
			case "env_phonecall":
				SpawnAnniversaryPhoneCall( entity );
				return true;
			case "player_giveitem":
				SpawnAnniversaryItemDrop( entity );
				return true;
			default:
				return false;
		}
	}

	private void SpawnAnniversaryPhoneCall( Entity entity )
	{
		var go = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin };
		var call = go.AddComponent<ScriptedPhoneCall>();
		call.TargetName = entity.TargetName;
		call.FirstLine = entity.GetInt( "phonedialog" );
		call.LineCount = entity.GetInt( "phonetime" );
		if ( call.FirstLine != 0 || call.LineCount != 0 )
		{
			call.RingTitle = ResolveTitle( "BOGCALL" );
			call.LineTitles = Enumerable.Range( 1, ScriptedPhoneCall.LineDelays.Length )
				.Select( number => ResolveTitle( $"BOGPHONE{number}" ) ).ToArray();
		}
		RegisterTarget( entity, call );
		WireTrigger( entity, call, delayed: false );
	}

	private void SpawnAnniversaryItemDrop( Entity entity )
	{
		var weapon = entity.GetString( "weaponname", "" );
		var path = "mount://{Host.Ident}/entities/items/{HalfLifeMount.PickupClass( weapon )}.prefab";
		if ( path is null && Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount halfLife )
		{
			var stockPath = $"mount://hl1/entities/items/{weapon}.prefab";
			if ( halfLife.GetByPath( stockPath ) is WeaponPickupLoader ) path = stockPath;
		}
		if ( path is null ) return;
		var go = new GameObject( true, EntityName( entity ) ) { WorldPosition = entity.Origin };
		var drop = go.AddComponent<PlayerItemDrop>();
		drop.TargetName = entity.TargetName;
		drop.PrefabPath = path;
		RegisterTarget( entity, drop );
	}
}

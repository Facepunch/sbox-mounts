using Sandbox;
using Sandbox.UI;
using System.Linq;
using System.Collections.Generic;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	[Sync( SyncFlags.FromHost )] public bool Victory { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ShowUntil { get; private set; }
	[Sync( SyncFlags.FromHost )] public int KillRatio { get; private set; }
	[Sync( SyncFlags.FromHost )] public int SecretRatio { get; private set; }
	[Sync( SyncFlags.FromHost )] public int TreasureRatio { get; private set; }
	// Same pair of unsigned 16-bit counts as WriteEpisodeVictoryStats.
	static int Counts( int count, int total ) => count << 16 | total;

	// Only scalar state crosses a map change. The new scene consumes each player once.
	const string ArrivalKey = "wolf3d.player_arrival";
	[ConVar( ArrivalKey )] static string Arrival { get; set; } = "";
	sealed record Traveller( float Health, int Weapons, int Equipped, Equipment.Progress Progress );
	sealed record Transfer( string Map, Dictionary<string, Traveller> Players );
	Dictionary<string, Traveller> arrivals;

	static string OwnerKey( PlayerController player )
	{
		var owner = player.Network.Owner;
		if ( owner == null ) return "local";
		return owner.SteamId.Value == 0 ? owner.Id.ToString() : owner.SteamId.Value.ToString();
	}

	void CarryTo( string destination )
	{
		var players = new Dictionary<string, Traveller>();
		foreach ( var (player, kit) in kits )
		{
			if ( !player.IsValid() || !kit.Inventory.IsValid() ||
				player.GetComponentInParent<IDamageable>() is not { Health: > 0 } vitals ) continue;

			// classic_scene.joinPolicy always supplies the base pair. PistolStart
			// replaces equipment and health at episode boundaries only.
			int weapons = 3, equipped = 1;
			if ( !Victory )
			{
				foreach ( var item in kit.Inventory.Items )
				{
					if ( item is not WolfGun gun ) continue;
					weapons |= 1 << gun.Tier;
					if ( item == kit.Inventory.ActiveItem ) equipped = gun.Tier;
				}
			}
			players[OwnerKey( player )] = new( Victory ? 100 : vitals.Health, weapons, equipped, kit.State.Capture( Victory ) );
		}
		LaunchArguments.GameSettings ??= new();
		LaunchArguments.GameSettings[ArrivalKey] = Json.Serialize( new Transfer( destination, players ) );
	}

	void ReadArrivals()
	{
		var json = LaunchArguments.GameSettings?.GetValueOrDefault( ArrivalKey ) ?? Arrival;
		LaunchArguments.GameSettings?.Remove( ArrivalKey );
		Arrival = "";
		if ( string.IsNullOrEmpty( json ) ) return;
		var here = $"mount://{MountId}/maps/{ClassicMap.Name( MapSlot, Spear )}.scene";
		if ( LaunchArguments.Map == here && Json.TryDeserialize<Transfer>( json, out var transfer ) &&
			transfer?.Map == here ) arrivals = transfer.Players;
	}

	Traveller TakeArrival( PlayerController player )
	{
		if ( arrivals == null || !arrivals.Remove( OwnerKey( player ), out var state ) ) return null;
		if ( arrivals.Count == 0 ) arrivals = null;
		return state;
	}

	bool changingFloor;
	internal int NextSlot => ClassicMap.NextSlot( MapSlot, Spear, SecretExit, Victory );

	async System.Threading.Tasks.Task AdvanceFloor()
	{
		if ( changingFloor || !Networking.IsHost || !Completed || NextSlot < 0 ) return;
		var destination = $"mount://{MountId}/maps/{ClassicMap.Name( NextSlot, Spear )}.scene";
		var previous = LaunchArguments.Map;
		CarryTo( destination );
		changingFloor = true;
		LaunchArguments.Map = destination;
		// Keep the current lobby and broadcast the new Sandbox scene to all clients.
		// Game.Load tears down the editor session and disconnects its clients.
		// Only offline sessions need the manual OnActive callback below.
		if ( !await Game.ChangeSceneAsync( Scene.Source.ResourcePath ) )
		{
			LaunchArguments.GameSettings?.Remove( ArrivalKey );
			LaunchArguments.Map = previous;
			changingFloor = false;
			return;
		}
		var scene = Game.ActiveScene;
		if ( !scene.IsValid() || Networking.IsActive || !Networking.IsHost || Connection.Local == null ||
			LaunchArguments.Map != destination || scene.GetAllComponents<PlayerController>().Any() ) return;
		scene.RunEvent<Component.INetworkListener>( listener =>
		{
			if ( listener.GetType().Name == "GameManager" ) listener.OnActive( Connection.Local );
		} );
	}

	GameObject summary;
	void ServiceCompletion()
	{
		if ( !Completed || Application.IsHeadless ) return;
		if ( Time.Now >= ShowUntil )
		{
			if ( summary.IsValid() ) summary.Destroy();
			return;
		}
		if ( summary.IsValid() )
		{
			// Only a new press after the stats appear may continue.
			if ( Networking.IsHost && Input.Pressed( "use" ) ) _ = AdvanceFloor();
			return;
		}
		summary = new GameObject( GameObject, false, "Floor result" );
		summary.NetworkMode = NetworkMode.Never;
		summary.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		summary.AddComponent<ScreenPanel>().ZIndex = 100;
		summary.AddComponent<FloorResult>().World = this;
		summary.Enabled = true;
	}
}

// cl_wolf3d_intermission with its eight-second display. Independent Sandbox
// sessions have no campaign totals, player freeze or auto-advance command.
public sealed class FloorResult : PanelComponent
{
	internal WolfWorld World;
	static string Clock( int seconds ) => $"{seconds / 60:D2}:{seconds % 60:D2}";
	static string Ratio( int pair )
	{
		int count = pair >>> 16, total = pair & 65535;
		return $"{(total == 0 ? 0 : count * 100 / total)}% ({count}/{total})";
	}

	protected override void OnTreeFirstBuilt()
	{
		if ( !World.IsValid() ) return;
		var w = World;
		Panel.Style.Set( "position:absolute; left:0; right:0; top:0; bottom:0; align-items:center; justify-content:center; pointer-events:none;" );
		var card = Panel.AddChild<Panel>();
		card.Style.Set( "width:420px; flex-direction:column; background-color:rgba(20,20,20,0.94); border-radius:4px; color:white; font-size:17px; padding-bottom:18px;" );
		var title = card.AddChild<Label>();
		title.Style.Set( "padding:6px 20px; font-size:23px; font-weight:bold; margin-bottom:12px;" );
		title.Style.BackgroundColor = w.Victory ? Color.FromBytes( 80, 60, 10 ) : Color.FromBytes( 60, 20, 20 );
		title.Text = w.Victory ? (w.Spear ? "CAMPAIGN COMPLETE" : "EPISODE COMPLETE") : $"FLOOR {w.FloorNumber} COMPLETED";
		void Row( string key, string value )
		{
			var line = card.AddChild<Panel>();
			line.Style.Set( "height:26px; padding:0 20px; justify-content:space-between;" );
			line.AddChild<Label>().Text = key;
			var number = line.AddChild<Label>();
			number.Style.Set( "color:#dcc88c;" );
			number.Text = value;
		}
		Row( "Time", Clock( w.CompletionTics / 70 ) );
		if ( !w.Victory )
		{
			int par = ClassicMap.Par( w.MapSlot, w.Spear );
			Row( "Par Time", par > 0 ? Clock( par ) : "??:??" );
			Row( "Bonus", w.CompletionBonus.ToString() );
		}
		Row( "Kill Ratio", Ratio( w.KillRatio ) );
		Row( "Secret Ratio", Ratio( w.SecretRatio ) );
		Row( "Treasure Ratio", Ratio( w.TreasureRatio ) );
		if ( w.NextSlot >= 0 )
		{
			string name = ClassicMap.Name( w.NextSlot, w.Spear ).ToUpperInvariant();
			Row( $"Next map  {name}", Networking.IsHost ? $"Press {Input.GetButtonOrigin( "use" )} to continue" : "Waiting for host" );
		}
	}
}

using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BlakeStone;

public sealed class ElevatorPanel : BlakeUse
{
	protected override void Operate( PlayerController player ) => World.OpenElevator( player );
}

public sealed partial class BlakeWorld
{
	sealed record Traveller( float Health, int Weapons, int Equipped, Supplies Kit );
	sealed class Campaign
	{
		internal int Cards, Unlocked, Skill;
		Dictionary<int, Visit> floors;
		Circuits circuits;
		internal Dictionary<int, Visit> Floors => floors ??= [];
		internal Circuits Circuits => circuits ??= new();
		internal readonly Dictionary<Guid, Traveller> Arrivals = [];
	}

	// Consumed only by the destination of a host-initiated scene replacement.
	static Campaign transfer;
	static string destination;
	Campaign campaign;
	bool travelling;
	readonly HashSet<Connection> viewing = [];

	static string SceneName( int slot ) => $"mount://bstone/maps/{Floor.Name( slot )}.scene";

	void StartCampaign()
	{
		if ( transfer != null && destination == SceneName( MapSlot ) && LaunchArguments.Map == destination )
			campaign = transfer;
		transfer = null;
		destination = null;
		campaign ??= new Campaign { Skill = Math.Clamp( Difficulty, 0, 3 ) };
		Skill = campaign.Skill;
		Cards = campaign.Cards;
		int floor = MapSlot % 15;
		if ( floor is >= 1 and <= 10 ) campaign.Unlocked |= 1 << (floor - 1);
	}

	void Depart()
	{
		campaign.Floors[MapSlot] = CaptureFloor();
		campaign.Cards = Cards;
		campaign.Arrivals.Clear();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var owner = player.Network.Owner ?? Connection.Local;
			if ( owner == null || !players.TryGetValue( owner, out var kit ) ||
				player.GetComponentInParent<IDamageable>() is not { Health: > 0 } vitals ||
				player.GetComponent<BaseInventoryComponent>() is not { } bag ) continue;
			int weapons = 1, equipped = -1;
			foreach ( var item in bag.Items )
			{
				if ( item is not BlakeGun gun ) continue;
				weapons |= 1 << gun.Rank;
				if ( item == bag.ActiveItem ) equipped = gun.Rank;
			}
			campaign.Arrivals[owner.Id] = new( vitals.Health, weapons, equipped, new Supplies
			{
				Charge = kit.Charge,
				Score = kit.Score,
				LifeScore = kit.LifeScore,
				Lives = kit.Lives,
				NextExtra = kit.NextExtra,
				Tokens = kit.Tokens
			} );
		}
	}

	Supplies Arrive( Connection owner, BaseInventoryComponent bag, IDamageable vitals, Supplies kit )
	{
		Give( bag, 0 );
		if ( !campaign.Arrivals.Remove( owner.Id, out var saved ) ) return kit;
		players[owner] = saved.Kit;
		vitals.Health = saved.Health;
		for ( int i = 1; i <= 4; i++ )
			if ( (saved.Weapons & (1 << i)) != 0 ) Give( bag, i );
		if ( saved.Equipped >= 0 && BlakeGun.Find( bag, saved.Equipped ) is { } gun ) bag.Switch( gun, false );
		return saved.Kit;
	}

	internal bool Busy( PlayerController player ) => travelling || viewing.Contains( player.Network.Owner ?? Connection.Local );

	internal void OpenElevator( PlayerController player )
	{
		var owner = player.Network.Owner ?? Connection.Local;
		if ( owner == null || won || !Elevator.CanOpen( MapSlot, player.EyeAngles.yaw, Busy( player ) ) ||
			player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) return;
		viewing.Add( owner );
		using ( Rpc.FilterInclude( owner ) ) ShowElevator( campaign.Unlocked, (Cards & 1) != 0 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowElevator( int mask, bool red )
	{
		OpenTransporter( mask, red, Networking.IsHost ? SelectFloor : null, CancelElevator );
	}

	[Rpc.Host]
	void CancelElevator() => viewing.Remove( Rpc.Caller ?? Connection.Local );

	void SelectFloor( int floor )
	{
		if ( !Networking.IsHost || travelling || won || !viewing.Remove( Connection.Local ) ) return;
		var result = Elevator.Resolve( MapSlot, campaign.Unlocked, floor, (Cards & 1) != 0 );
		if ( menu.IsValid() && result.Message.Length > 0 ) menu.Reply( result.Message );
		if ( result.Slot >= 0 ) _ = Travel( result.Slot, result.SpendRed );
	}

	internal void DirectFloor( PlayerController player, int slot )
	{
		if ( player.IsProxy || Busy( player ) || player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) return;
		_ = Travel( slot, false );
	}

	async Task Travel( int slot, bool paid )
	{
		if ( !Networking.IsHost || travelling || won || slot < 0 || slot >= 90 || slot == 74 ||
			slot / 15 != MapSlot / 15 || paid && (Cards & 1) == 0 ) return;
		travelling = true;
		var previous = LaunchArguments.Map;
		string target = SceneName( slot );
		bool changed = false;
		try
		{
			if ( paid )
			{
				Spend( 1 );
				await Task.DelaySeconds( 3 );
			}
			if ( !IsValid || !Active || Scene != Game.ActiveScene || won ) return;
			var host = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
			if ( host?.Body is { MotionEnabled: true } body )
			{
				heldBody = body;
				body.MotionEnabled = false;
			}
			Depart();
			transfer = campaign;
			destination = LaunchArguments.Map = target;
			changed = await Game.ChangeSceneAsync( Scene.Source.ResourcePath );
			var scene = Game.ActiveScene;
			if ( changed && scene.IsValid() && !Networking.IsActive && Networking.IsHost &&
				Connection.Local != null && LaunchArguments.Map == target && !scene.GetAllComponents<PlayerController>().Any() )
				scene.RunEvent<Component.INetworkListener>( listener =>
				{
					if ( listener.GetType().Name == "GameManager" ) listener.OnActive( Connection.Local );
				} );
		}
		finally
		{
			if ( transfer == campaign && !changed ) { transfer = null; destination = null; }
			if ( !changed && IsValid )
			{
				if ( LaunchArguments.Map == target ) LaunchArguments.Map = previous;
				if ( paid ) Cards |= 1;
				if ( heldBody.IsValid() ) heldBody.MotionEnabled = true;
				heldBody = null;
				campaign.Arrivals.Clear();
				campaign.Floors.Remove( MapSlot );
				travelling = false;
			}
		}
	}
}

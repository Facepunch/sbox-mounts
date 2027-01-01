using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>Where a player is while they play as a Typhon: out of sight, out of harm, and looking at it from behind.</summary>
[Title( "Typhon Seat" ), Category( "Prey" ), Icon( "airline_seat_recline_normal" )]
public sealed class TyphonSeat : BaseChair, Component.IDamageable.IEvents
{
	/// <summary>The camera that circles a seat looks at a point this far above it.</summary>
	internal const float ViewHeight = 40;

	PlayerController seated;
	bool wasThirdPerson;
	TimeSince satDown = 10;

	/// <summary>The camera has gone to it, and isn't still where they stood.</summary>
	internal bool Settled => satDown > FirstLook.Lasts;
	readonly HashSet<ModelRenderer> hidden = new();

	Typhon Typhon => GetComponentInParent<Typhon>();

	/// <summary>Seats a player without them asking. Host only.</summary>
	internal void Take( PlayerController player )
	{
		if ( !CanEnter( player ) )
			return;
		player.GameObject.SetParent( SeatPosition ?? GameObject );
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Host ) )
			Sit( player );
	}

	/// <summary>Somebody who has changed can't just get up from it, and changes back first. The host asks.</summary>
	public override bool CanLeave( PlayerController player )
	{
		if ( Typhon is not { Changed: true, Dying: false, Ready: true } typhon )
			return base.CanLeave( player );
		TyphonReturn.Begin( player, typhon );
		return false;
	}

	public override bool CanEnter( PlayerController player ) => base.CanEnter( player ) && Typhon is { Playable: true, Ready: true, Dying: false };

	protected override void OnUpdate()
	{
		var now = GetOccupant();
		if ( now != seated )
		{
			if ( seated.IsValid() )
				LetGo( seated );
			else
				hidden.Clear();

			seated = now;
			if ( now is not null && !now.IsProxy )
			{
				// Whoever has only just become this was shown to themselves for that
				wasThirdPerson = TyphonChange.SawThemselves ?? now.ThirdPerson;
				TyphonChange.SawThemselves = null;
				now.ThirdPerson = true;
				// Looking the way it does
				FirstLook.Make( now, new Angles( 8, Typhon?.WorldRotation.Yaw() ?? 0, 0 ) );
				satDown = 0;
			}
		}
	}

	/// <summary>
	/// The player's looks stay on, and just aren't drawn. Turning them off upsets mods that dress players, and those
	/// turn them back on besides.
	/// </summary>
	protected override void OnPreRender()
	{
		if ( !seated.IsValid() )
			return;
		foreach ( var renderer in seated.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( !renderer.SceneObject.IsValid() || !renderer.SceneObject.RenderingEnabled )
				continue;
			renderer.SceneObject.RenderingEnabled = false;
			hidden.Add( renderer );
		}
	}

	/// <summary>
	/// They came here with nothing in their hands, so there's nothing that would be put back in them. It can't be done before the
	/// game has noticed that they're up.
	/// </summary>
	static async System.Threading.Tasks.Task Arm( PlayerController player )
	{
		await GameTask.DelaySeconds( 0.25f );
		if ( player.IsValid() && player.GetComponentInParent<BaseChair>() is null && player.GetComponent<BaseInventoryComponent>() is { } inventory && !inventory.ActiveItem.IsValid() )
			inventory.SwitchToBest();
	}

	void LetGo( PlayerController player )
	{
		foreach ( var renderer in hidden )
		{
			if ( renderer.IsValid() && renderer.SceneObject.IsValid() )
				renderer.SceneObject.RenderingEnabled = true;
		}
		hidden.Clear();
		if ( Networking.IsHost && !Scene.IsLoading )
			_ = Arm( player );
		if ( player.IsProxy )
			return;
		if ( TyphonReturn.Of( player ) is { } change )
			change.ThenSee( wasThirdPerson );
		else
			player.ThirdPerson = wasThirdPerson;
	}

	protected override void OnDestroy()
	{
		var player = seated;
		if ( player.IsValid() )
			LetGo( player );
		base.OnDestroy();
		// It may have been removed from high up. Nobody is hurt by that
		if ( player.IsValid() && !player.IsProxy && !Scene.IsLoading && Scene.PhysicsWorld.IsValid() )
		{
			var at = player.WorldPosition;
			var ground = Scene.Trace.Ray( at + Vector3.Up * 10, at - Vector3.Up * 3000 ).WithoutTags( "trigger", "player", "npc" ).IgnoreDynamic().Run();
			if ( ground.Hit && !ground.StartedSolid )
				player.WorldPosition = ground.HitPosition + Vector3.Up;
		}
	}

	/// <summary>
	/// What would hurt the player inside hurts the Typhon instead: people aim at the player, whom a small one doesn't
	/// quite cover. An explosion finds the Typhon by itself.
	/// </summary>
	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( !seated.IsValid() || !e.Victim.IsValid() || e.Victim != seated.GameObject && !seated.GameObject.IsDescendant( e.Victim ) )
			return;
		e.Cancelled = true;
		if ( Networking.IsHost && Typhon is { Dying: false } typhon && e.DamageInfo.Attacker != typhon.GameObject && !e.DamageInfo.Tags.Contains( "explosion" ) && !e.DamageInfo.Tags.Contains( "fall" ) )
			((Component.IDamageable)typhon).OnDamage( e.DamageInfo );
	}
}

/// <summary>
/// Which way a player looks as they sit down. The engine has them look at nothing in particular then, somewhere in the first few
/// frames, and the game takes its camera's place from that.
/// </summary>
[Hide]
public sealed class FirstLook : Component, PlayerController.IEvents
{
	internal const float Lasts = 0.3f;

	PlayerController player;
	Angles to;
	TimeSince age;

	internal static void Make( PlayerController player, Angles to )
	{
		var go = new GameObject( player.GameObject, true, "First look" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var made = go.AddComponent<FirstLook>();
		(made.player, made.to, made.age) = (player, to, 0);
		player.EyeAngles = to;
	}

	void PlayerController.IEvents.PreInput()
	{
		if ( player.IsValid() && age < Lasts && player.GetComponentInParent<BaseChair>() is not null )
			player.EyeAngles = to;
	}

	protected override void OnUpdate()
	{
		if ( age > Lasts )
			DestroyGameObject();
	}
}

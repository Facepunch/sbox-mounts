using System;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

namespace Prey;

/// <summary>
/// Somebody becoming a Typhon, the way a Mimic becomes a chair: they come apart, are in several places at once and darker each
/// time, are drawn into the size of what they'll be, and then that's what stands there. The host says when, and everyone sees it.
/// </summary>
[Hide]
public sealed class TyphonChange : Component
{
	[Sync( SyncFlags.FromHost )] public PlayerController Player { get; private set; }
	[Sync( SyncFlags.FromHost )] public string KindId { get; private set; }
	[Sync( SyncFlags.FromHost )] public Typhon Into { get; private set; }

	/// <summary>How long they come apart, how long it takes to be whole again after that, and when it's given up on, in seconds.</summary>
	const float Tears = 1.5f, Settles = 1.1f, Longest = 25;

	TyphonKind kind;
	Task<TyphonAssets> loading;
	TimeSince age, whole;
	TimeUntil step;
	bool arrived, eased, burst;
	StandsStill still;
	TornBody torn;

	/// <summary>How they saw themselves before, for when they're themselves again. Only ever about who plays on this machine.</summary>
	internal static bool? SawThemselves { get; set; }

	internal static bool IsChanging( PlayerController player ) => player.Scene.GetAllComponents<TyphonChange>().Any( x => x.Player == player );

	/// <summary>Host only.</summary>
	internal static void Begin( PlayerController player, TyphonKind kind )
	{
		var go = player.Scene.CreateObject( true );
		go.Name = "Typhon change";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = player.WorldPosition;
		var change = go.AddComponent<TyphonChange>();
		(change.Player, change.KindId) = (player, kind.Id);
		go.NetworkSpawn();
		// Nothing's in their hands while they come apart
		player.GetComponent<BaseInventoryComponent>()?.ForceHolster();
		TyphonDread.Strike( player, Tears + 1.6f );
	}

	/// <summary>How long what's left of them is still about once there's something else in their place, in seconds.</summary>
	const float Lingers = 0.4f;

	Vector3 Middle => Player.WorldPosition + Vector3.Up * Player.CurrentHeight * 0.5f;

	protected override void OnStart()
	{
		age = 0;
		kind = TyphonKind.Get( KindId );
		if ( PreyGameMount.Current is not { } host || kind is null || !Player.IsValid() )
			return;
		// It's to be there when it's needed
		loading = host.GetAssets( kind );
		if ( Application.IsDedicatedServer )
			return;
		_ = TyphonPictures.Load( host );
		torn = new TornBody( GameObject, () => Player.IsValid() && Player.Renderer.IsValid() ? Player.Renderer.GameObject : null );
		if ( !Player.IsProxy )
		{
			SawThemselves = Player.ThirdPerson;
			Player.ThirdPerson = true;
			still = StandsStill.Make( Player );
		}
		EffectPlayer.At( Scene, new Transform( Vector3.Zero, Rotation.LookAt( Vector3.Up ) ), GameObject, Tears, 1.4f, TyphonDress.MorphIn );
		TyphonSpot.Leave( Scene, Middle, new[] { "Play_Power_Mimic_In", "Play_Mimic_mvmt_MorphIn" } );
	}

	protected override void OnUpdate()
	{
		if ( kind is null || !Player.IsValid() )
		{
			if ( Networking.IsHost )
				DestroyGameObject();
			return;
		}
		if ( !arrived )
			WorldPosition = Middle;
		if ( Networking.IsHost )
			Decide();
		if ( !IsValid || Application.IsDedicatedServer )
			return;

		if ( !arrived && Into.IsValid() && Into.Ready && Player.GetComponentInParent<TyphonSeat>() is not null )
		{
			arrived = true;
			whole = 0;
			Release();
		}
		if ( arrived )
		{
			// It doesn't hold together yet either
			if ( Into.IsValid() && whole < Settles )
				TyphonGlitch.Shake( Into, MathX.Lerp( 1.9f, 0.6f, whole / Settles ), 0.05f );
			if ( whole > Lingers )
				torn?.Clear();
			else if ( step )
			{
				step = Game.Random.Float( 0.03f, 0.07f );
				torn?.Flicker( 1 - whole / Lingers );
			}
			return;
		}
		if ( torn is not null && step )
		{
			step = Game.Random.Float( 0.035f, MathX.Lerp( 0.13f, 0.06f, Gone ) );
			Jump();
		}
	}

	/// <summary>How far along they are, from 0 to 1.</summary>
	float Gone => Math.Clamp( age / Tears, 0, 1 );

	void Decide()
	{
		if ( age > Longest || arrived && whole > Settles || Player.GetComponentInParent<BaseChair>() is not null && !Into.IsValid() )
		{
			DestroyGameObject();
			return;
		}
		if ( age < Tears || loading is null || !loading.IsCompleted )
			return;
		if ( loading.IsFaulted || loading.IsCanceled )
		{
			DestroyGameObject();
			return;
		}
		if ( !eased )
		{
			eased = true;
			var made = TyphonPrefab.Create( kind, true, new Transform( Player.WorldPosition, Rotation.FromYaw( Player.EyeAngles.yaw ) ) );
			Into = made.GetComponent<Typhon>();
			Into.Of = Player;
			Into.Changed = true;
			made.NetworkSpawn();
		}
		if ( !burst && Into.IsValid() && Into.Ready )
		{
			burst = true;
			TyphonBurst.Make( Scene, Into.WorldPosition + Vector3.Up * kind.Height * Space.Metre * 0.5f, MathF.Max( kind.Height * Space.Metre * 0.6f, 40 ), BurstLook.Ink, "Play_Mimic_Appear", TyphonDress.Pops );
			whole = 0;
			if ( Application.IsDedicatedServer )
				arrived = true;
		}
	}

	/// <summary>They're somewhere else for a few frames, more than once, and less and less like themselves.</summary>
	void Jump()
	{
		float gone = Gone;
		// On the way to being as large as that is
		torn.Jump( Middle, gone, MathX.Lerp( 1, Math.Clamp( kind.Height * Space.Metre / MathF.Max( Player.CurrentHeight, 20 ), 0.35f, 2.2f ), gone * gone ) );
	}

	/// <summary>Their own body stays on, and just isn't drawn, as while they sit in a Typhon.</summary>
	protected override void OnPreRender()
	{
		if ( !arrived && Player.IsValid() )
			torn?.Hide();
	}

	/// <summary>They have a say in where they go again.</summary>
	void Release()
	{
		still?.End();
		still = null;
	}

	protected override void OnDestroy()
	{
		Release();
		torn?.Clear();
		// Nothing came of it
		if ( !arrived && SawThemselves is { } before && Player.IsValid() && !Player.IsProxy )
			(Player.ThirdPerson, SawThemselves) = (before, null);
	}
}

/// <summary>As long as it's there, whoever plays on this machine stays where they are, whatever they press.</summary>
[Hide]
public sealed class StandsStill : Component, PlayerController.IEvents
{
	PlayerController player;
	bool moved;

	internal static StandsStill Make( PlayerController player )
	{
		var go = new GameObject( player.GameObject, true, "Stands still" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var made = go.AddComponent<StandsStill>();
		(made.player, made.moved) = (player, player.UseInputControls);
		player.UseInputControls = false;
		player.WishVelocity = Vector3.Zero;
		return made;
	}

	/// <summary>The game says anew each frame whether they may move, just before this.</summary>
	void PlayerController.IEvents.PreInput()
	{
		if ( !player.IsValid() )
			return;
		player.UseInputControls = false;
		player.WishVelocity = Vector3.Zero;
	}

	internal void End()
	{
		if ( player.IsValid() && moved )
			player.UseInputControls = true;
		player = null;
		if ( this.IsValid() )
			DestroyGameObject();
	}
}

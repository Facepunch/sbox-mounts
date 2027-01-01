using System;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// A Typhon that's somebody becoming them again: it comes apart as they once did, is drawn into the size of a person, bursts, and
/// they're what's left, in several places at first and dark until it's all one. The host says when, and everyone sees it.
/// </summary>
[Hide]
public sealed class TyphonReturn : Component
{
	[Sync( SyncFlags.FromHost )] public PlayerController Player { get; private set; }
	[Sync( SyncFlags.FromHost )] public Typhon From { get; private set; }

	/// <summary>Where the last of it was, and that it's gone.</summary>
	[Sync( SyncFlags.FromHost )] public bool Out { get; private set; }

	/// <summary>How long it comes apart, how long they take to be whole after that, and how long they can't move for of that, in seconds.</summary>
	const float Tears = 1.15f, Settles = 0.95f, Stands = 0.45f;

	TimeSince age, since;
	TimeUntil step;
	bool begun, risen, freed;
	bool? sawThemselves;
	float height;
	StandsStill still;
	TornBody torn, whole;

	internal static TyphonReturn Of( PlayerController player ) => player.Scene.GetAllComponents<TyphonReturn>().FirstOrDefault( x => x.Player == player );
	internal static bool IsReturning( Typhon typhon ) => typhon.Scene.GetAllComponents<TyphonReturn>().Any( x => x.From == typhon && !x.Out );

	/// <summary>Host only.</summary>
	internal static void Begin( PlayerController player, Typhon from )
	{
		if ( Of( player ) is not null )
			return;
		var go = player.Scene.CreateObject( true );
		go.Name = "Typhon return";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = from.Middle;
		var made = go.AddComponent<TyphonReturn>();
		(made.Player, made.From) = (player, from);
		go.NetworkSpawn();
	}

	/// <summary>They see themselves from outside until it's over, and as they did before from then on. On their own machine.</summary>
	internal void ThenSee( bool themselves ) => sawThemselves = themselves;

	Vector3 PlayerMiddle => Player.WorldPosition + Vector3.Up * Player.CurrentHeight * 0.5f;

	protected override void OnStart()
	{
		age = 0;
		if ( Application.IsDedicatedServer || !From.IsValid() || From.Kind is null )
			return;
		begun = true;
		height = From.Kind.Height * Space.Metre;
		if ( PreyGameMount.Current is { } host )
			_ = TyphonPictures.Load( host );
		torn = new TornBody( GameObject, () => From.IsValid() && From.Renderer.IsValid() ? From.Renderer.GameObject : null );
		whole = new TornBody( GameObject, () => Player.IsValid() && Player.Renderer.IsValid() ? Player.Renderer.GameObject : null );
		EffectPlayer.At( Scene, new Transform( Vector3.Zero, Rotation.LookAt( Vector3.Up ) ), GameObject, Tears, Math.Clamp( height / 72, 0.7f, 2 ), TyphonDress.MorphIn );
		TyphonSpot.Leave( Scene, WorldPosition, new[] { "Play_Mimic_mvmt_MorphIn", "Play_Mimic_Glitch" } );
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost )
			Decide();
		if ( !IsValid || !begun || !Player.IsValid() )
			return;
		bool up = Player.GetComponentInParent<BaseChair>() is null;
		if ( !risen && Out && up )
		{
			(risen, since) = (true, 0);
			torn.Clear();
			if ( !Player.IsProxy )
			{
				Player.ThirdPerson = true;
				still = StandsStill.Make( Player );
			}
			TyphonSpot.Leave( Scene, PlayerMiddle, new[] { "Play_Power_Mimic_Out" } );
		}
		if ( !risen )
		{
			if ( From.IsValid() && !From.Dying )
				WorldPosition = From.Middle;
			if ( !step || Out || !From.IsValid() || From.Dying )
				return;
			float gone = Math.Clamp( age / Tears, 0, 1 );
			step = Game.Random.Float( 0.035f, MathX.Lerp( 0.13f, 0.06f, gone ) );
			TyphonGlitch.Shake( From, MathX.Lerp( 0.8f, 2, gone ), 0.08f );
			// On the way to being as large as they are
			float size = Math.Clamp( MathF.Max( Player.CurrentHeight, 20 ) / MathF.Max( height, 10 ), 0.3f, 2.6f );
			torn.Jump( WorldPosition, gone, MathX.Lerp( 1, size, gone * gone ), Math.Clamp( height / 72, 0.6f, 2 ) );
			return;
		}

		WorldPosition = PlayerMiddle;
		if ( !freed && since > Stands )
			Free();
		if ( since > Settles )
		{
			End();
			return;
		}
		if ( !step )
			return;
		float left = 1 - since / Settles;
		step = Game.Random.Float( 0.035f, MathX.Lerp( 0.12f, 0.06f, left ) );
		whole.Jump( PlayerMiddle, left * 0.95f, 1 );
	}

	void Decide()
	{
		if ( !Player.IsValid() )
		{
			if ( From.IsValid() )
				From.DestroyGameObject();
			DestroyGameObject();
			return;
		}
		if ( Out )
		{
			// The machines that show it have it end by themselves
			if ( age > Tears + Settles + 0.6f )
				DestroyGameObject();
			return;
		}
		// Something else has got them out of it, or it's been killed
		bool gone = !From.IsValid() || From.Dying || From.Pilot != Player;
		if ( gone )
		{
			DestroyGameObject();
			return;
		}
		if ( age < Tears )
			return;
		TyphonBurst.Make( Scene, From.Middle, MathF.Max( height > 0 ? height * 0.5f : From.Kind.Height * Space.Metre * 0.5f, 40 ), BurstLook.Ink, "Play_Mimic_Appear", TyphonDress.Pops );
		Out = true;
		age = Tears;
		From.Release( Player );
	}

	protected override void OnPreRender()
	{
		if ( !begun )
			return;
		if ( risen )
			whole.Hide();
		else if ( !Out )
			torn.Hide();
	}

	/// <summary>They have a say in where they go again.</summary>
	void Free()
	{
		freed = true;
		still?.End();
		still = null;
	}

	void End()
	{
		if ( !begun )
			return;
		begun = false;
		Free();
		torn.Clear();
		whole.Clear();
		if ( sawThemselves is { } before && Player.IsValid() && !Player.IsProxy )
			Player.ThirdPerson = before;
		sawThemselves = null;
	}

	protected override void OnDestroy() => End();
}

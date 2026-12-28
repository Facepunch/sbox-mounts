using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;

namespace Prey;

/// <summary>
/// Someone whose mind a Telepath has taken over. Those with a gun turn it on their own, and the others run up to people
/// and burst. It ends with the Telepath.
/// </summary>
public sealed class TyphonThrall : Component
{
	/// <summary>From how near they burst, how far that reaches, and how long it takes them. As in the game.</summary>
	const float Near = 4, Reach = 7, Fuse = 0.5f;

	[Sync( SyncFlags.FromHost )] public Typhon Master { get; private set; }

	/// <summary>About to burst.</summary>
	[Sync( SyncFlags.FromHost )] public bool Bursting { get; private set; }

	BaseNpc npc;
	string was;
	GameObject friend, looks, prey;
	bool freed;
	TimeUntil fuse, steer, calm, look;

	/// <summary>Host only.</summary>
	internal static void Take( Typhon master, BaseNpc npc )
	{
		if ( npc.GetComponent<TyphonThrall>() is not null )
			return;
		var thrall = npc.AddComponent<TyphonThrall>( false );
		thrall.Master = master;
		thrall.npc = npc;
		thrall.was = npc.Faction;
		thrall.friend = master.Pilot?.GameObject;
		thrall.Enabled = true;
		npc.Faction = Factions.Monster;
		if ( thrall.friend.IsValid() )
			npc.SetRelationship( thrall.friend, Disposition.Neutral );
		if ( Networking.IsActive )
			npc.GameObject.Network.Refresh();
	}

	protected override void OnStart()
	{
		npc ??= GetComponent<BaseNpc>();
		looks = TyphonEffects.Taken( GameObject, npc.EyeHeight );
	}

	protected override void OnUpdate()
	{
		// Everyone sees to this for themselves
		if ( looks.IsValid() && (!Master.IsValid() || Master.Health <= 0 || !npc.IsValid() || npc.Health <= 0) )
			looks.Destroy();
		if ( Bursting && looks.IsValid() )
			looks.LocalScale = Vector3.One * (1 + Game.Random.Float( 0, 0.6f ));
		if ( !Networking.IsHost )
			return;

		if ( !npc.IsValid() || npc.Health <= 0 )
		{
			End();
			return;
		}
		if ( !Master.IsValid() || Master.Dying || Master.Health <= 0 )
		{
			Free();
			return;
		}

		KeepCalm();
		if ( npc is not BaseCombatNpc { Weapon: { } weapon } || !weapon.IsValid() )
			RunAndBurst();
	}

	/// <summary>Some people run from Typhon, whatever side they're on.</summary>
	void KeepCalm()
	{
		if ( !calm )
			return;
		calm = 1;
		foreach ( var typhon in Scene.GetAllComponents<Typhon>() )
		{
			if ( npc.GetDisposition( typhon.GameObject ) is Disposition.Fearful or Disposition.Hostile )
				npc.SetRelationship( typhon.GameObject, Disposition.Neutral );
		}
	}

	void RunAndBurst()
	{
		if ( npc is Person { Stuck: true } )
		{
			Bursting = false;
			npc.Movement?.Stop();
			return;
		}
		if ( Bursting )
		{
			npc.Movement?.Stop();
			if ( fuse )
				Burst();
			return;
		}

		if ( look )
		{
			look = 0.5f;
			prey = Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ) )
				.Where( x => x != GameObject && x != friend && x.WorldPosition.Distance( WorldPosition ) < 30 * Space.Metre && BaseNpc.IsLiveTarget( x )
					&& Master.GetDisposition( x ) == Disposition.Hostile )
				.OrderBy( x => x.WorldPosition.Distance( WorldPosition ) ).FirstOrDefault();
		}
		if ( npc.Movement is not { } movement )
			return;
		// They stay with it until it has enough of them, other than for who comes close
		if ( Master.StillGathers && (!prey.IsValid() || prey.WorldPosition.Distance( WorldPosition ) > 7 * Space.Metre) )
		{
			if ( steer )
			{
				steer = 0.5f;
				var below = Master.Below( Master.WorldPosition );
				if ( below.Distance( WorldPosition ) > 4 * Space.Metre )
					movement.MoveTo( below, 2.5f * Space.Metre, movement.WalkSpeed );
				else
					movement.Stop();
			}
			return;
		}
		if ( !prey.IsValid() )
			return;

		if ( prey.WorldPosition.Distance( WorldPosition ) < Near * Space.Metre )
		{
			Bursting = true;
			fuse = Fuse;
			return;
		}
		// Whatever it means to do by itself, this is where it goes
		if ( steer )
		{
			steer = 0.1f;
			movement.MoveTo( prey.WorldPosition, 40, movement.RunSpeed );
		}
	}

	void Burst()
	{
		var at = WorldPosition + Vector3.Up * npc.EyeHeight * 0.8f;
		float radius = Reach * Space.Metre;
		TyphonBurst.Make( Scene, at, radius * 0.5f, BurstLook.Psychic, "Play_Telepath_Projectile_KineticBlast_End", TyphonDress.Hit( ShotLook.Psychic, false, false ) );
		// Once it has ended there's nothing left to ask
		var (scene, master, self, spared) = (Scene, Master, npc, friend);
		End();
		foreach ( var victim in Typhon.Victims( scene, at, radius, master ).Where( x => x != self.GameObject && x != spared ).ToArray() )
		{
			float far = Math.Clamp( Typhon.MiddleOf( victim ).Distance( at ) / radius, 0, 1 );
			var away = (Typhon.MiddleOf( victim ) - at).WithZ( 0 ).Normal;
			master.Hurt( victim, 40 * (1 - far * 0.8f), away );
			master.Push( victim, (away + Vector3.Up * 0.4f) * 5 * Space.Metre );
		}
		master.Hurt( self.GameObject, 10000, Vector3.Up );
	}

	/// <summary>Is gone, on every machine.</summary>
	void End()
	{
		var whole = GameObject;
		Destroy();
		if ( Networking.IsActive && whole.IsValid() )
			whole.Network.Refresh( this );
	}

	/// <summary>They come to.</summary>
	internal void Free()
	{
		if ( freed || !npc.IsValid() )
			return;
		freed = true;
		npc.Faction = was;
		if ( friend.IsValid() )
			npc.ClearRelationship( friend );
		// Nobody holds what they did against them, nor they against others
		foreach ( var other in Scene.GetAllComponents<BaseNpc>() )
		{
			npc.ClearRelationship( other.GameObject );
			if ( other is not Typhon )
				other.ClearRelationship( npc.GameObject );
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			npc.ClearRelationship( player.GameObject );
		End();
	}

	protected override void OnDestroy() => looks?.Destroy();
}

/// <summary>A body that a Phantom is about to rise from.</summary>
public sealed class TyphonGenesis : Component
{
	/// <summary>Seconds that it takes, and how far up the body is taken, in metres.</summary>
	const float Lasts = 3, Lifts = 1.3f;

	/// <summary>Who raises it. Host only.</summary>
	internal Typhon Maker { get; private set; }

	/// <summary>Whose body it is.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject Body { get; private set; }

	/// <summary>What they become.</summary>
	[Sync( SyncFlags.FromHost )] public string Becomes { get; private set; }

	GameObject friend, foe, head;
	TimeSince age;
	TimeUntil nextJolt;
	float height;

	static readonly string[] kinds = { "phantom", "phantom", "phantom", "phantometheric", "phantomthermal", "phantomvoltaic" };

	internal static Vector3 MiddleOf( GameObject body )
		=> body.GetComponentInChildren<ModelPhysics>() is { Bodies.Count: > 0 } physics && physics.Bodies[0].Component.IsValid() ? physics.Bodies[0].Component.WorldPosition : body.WorldPosition;

	/// <summary>Host only.</summary>
	internal static void Begin( Typhon maker, GameObject body, GameObject foe )
	{
		var go = maker.Scene.CreateObject( true );
		go.Name = "Typhon genesis";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = MiddleOf( body );
		var genesis = go.AddComponent<TyphonGenesis>();
		(genesis.Maker, genesis.Body, genesis.foe, genesis.friend) = (maker, body, foe, maker.Pilot?.GameObject);
		genesis.height = MathF.Max( genesis.Floor().z + Lifts * Space.Metre, go.WorldPosition.z );
		genesis.Becomes = Game.Random.FromArray( kinds );
		go.NetworkSpawn();
	}

	/// <summary>What's below the body.</summary>
	Vector3 Floor()
	{
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 20, WorldPosition - Vector3.Up * 200 ).IgnoreGameObjectHierarchy( Body ).WithoutTags( "trigger", "player", "npc", "ragdoll" ).IgnoreDynamic().Run();
		return ground.Hit ? ground.HitPosition : WorldPosition;
	}

	protected override void OnStart()
	{
		age = 0;
		// It's to be there at once when it's done
		if ( !Application.IsDedicatedServer && Becomes is not null && PreyGameMount.Current is { } host )
			_ = host.GetAssets( TyphonKind.Get( Becomes ) );
		// These see to it themselves that they go up
		var up = Rotation.Identity;
		if ( EffectPlayer.At( Scene, new Transform( WorldPosition, up ), GameObject, Lasts, 1, TyphonDress.Raise ) is null )
		{
			TyphonEffects.BuildGenesis( GameObject, Lasts );
		}
		else
		{
			head = new GameObject( GameObject, true, "head" );
			head.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			EffectPlayer.At( Scene, new Transform( WorldPosition, up ), head, Lasts, 1, TyphonDress.Lifted );
		}
		TyphonSpot.Put( GameObject, "Play_Weaver_Phantom_Genesis_Raise_LP" );
	}

	protected override void OnUpdate()
	{
		if ( head.IsValid() && Body.IsValid() )
			head.WorldPosition = TyphonFeast.HeadOf( Body );
		if ( IsProxy )
			return;
		// Without the one that does it, it only falls back
		if ( !Body.IsValid() || !Maker.IsValid() || Maker.Dying )
		{
			DestroyGameObject();
			return;
		}
		WorldPosition = MiddleOf( Body );
		if ( age > Lasts )
			Rise();
	}

	/// <summary>It's taken up by the middle, with all else hanging from that, and jerks about ever more.</summary>
	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !Body.IsValid() || Body.GetComponentInChildren<ModelPhysics>() is not { Bodies.Count: > 0 } physics || physics.Bodies[0].Component is not { } middle || !middle.IsValid() )
			return;
		float delta = Time.Delta, gravity = -Scene.PhysicsWorld.Gravity.z, begun = Math.Clamp( age / 0.5f, 0, 1 );
		float rises = Math.Clamp( (height + MathF.Sin( age * 2.2f ) * 4 - middle.WorldPosition.z) * 4, -80, 110 * begun );
		bool jolts = nextJolt && age > 0.8f;
		if ( jolts )
			nextJolt = Game.Random.Float( 0.12f, 0.4f );
		foreach ( var one in physics.Bodies )
		{
			if ( one.Component is not { } part || !part.IsValid() )
				continue;
			// Nearly weightless, as if it were in water, and all about the middle comes along with that
			float near = Math.Clamp( 1.5f - part.WorldPosition.Distance( middle.WorldPosition ) / (0.5f * Space.Metre), 0, 1 );
			var goes = part.Velocity + Vector3.Up * gravity * delta * MathX.Lerp( 0.75f, 1, near ) * begun;
			goes.z = MathX.Lerp( goes.z, rises, Math.Clamp( delta * 14 * near, 0, 1 ) );
			goes *= MathF.Exp( -2.5f * begun * delta );
			if ( jolts && Game.Random.Float() < 0.4f )
				goes += Vector3.Random * 22 * (1 + age);
			part.Velocity = goes;
			part.AngularVelocity *= MathF.Exp( -3 * begun * delta );
		}
		middle.Velocity = Vector3.Lerp( middle.Velocity, new Vector3( 0, 0, rises ), Math.Clamp( delta * 14, 0, 1 ) );
	}

	/// <summary>What it was is gone, and a Phantom comes out of it, falls, and gets up.</summary>
	void Rise()
	{
		var at = WorldPosition;
		var along = (TyphonFeast.HeadOf( Body ) - at).WithZ( 0 );
		along = along.Length > 3 ? along.Normal : Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward;
		TyphonBurst.Make( Scene, at, 45, BurstLook.Ink, "Play_Weaver_Phantom_Genesis_Complete", TyphonDress.RaisedPhantom );
		var floor = Floor();
		Body.Destroy();

		var kind = TyphonKind.Get( Becomes );
		int which = Game.Random.Int( 0, kind.Rig.Risings.Length - 1 );
		// On its front its head is before it, and on its back behind
		var lies = Rotation.LookAt( which == 0 ? along : -along );
		var made = TyphonPrefab.Create( kind, false, new Transform( at.WithZ( MathF.Max( at.z - 0.2f * Space.Metre, floor.z ) ), lies ) );
		var phantom = made.GetComponent<Typhon>();
		(phantom.Opening, phantom.Drops) = (kind.Rig.Risings[which], true);
		Maker.Belongs( phantom, foe );
		phantom.Friend = friend;
		made.NetworkSpawn();
		DestroyGameObject();
	}
}

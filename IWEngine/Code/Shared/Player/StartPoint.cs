namespace IWEngine;

/// <summary>A place that someone chose, where matches of a game let people start.</summary>
[Title( "Spawn Point" )]
public sealed class StartPoint : Component, Component.IPressable
{
	const string Marker = "models/dev/playerstart_tint.vmdl";
	const float WalkNear = 80, LabelHigh = 84;

	[Title( "Keep the Map's Spawn Points" ), Group( "Call of Duty Spawn Points" )]
	[ConVar( "iw.map_starts", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Spawn points that you placed are used together with those of the map. Otherwise the map's own ones aren't used any more by a team that you placed some for." )]
	public static bool KeepsOthers { get; set; }

	/// <summary>The game whose matches use it.</summary>
	[Property, Hide] public string GameId { get; set; }
	/// <summary>Zombies come from here, and not players.</summary>
	[Property, Hide] public bool IsForZombies { get; set; }
	/// <summary>Whether teams make a difference in that game.</summary>
	[Property, Hide] public bool HasTeams { get; set; }
	[Property, Hide] public ModelRenderer Renderer { get; set; }
	[Property, Hide] public TextRenderer Label { get; set; }
	/// <summary>Where Sandbox itself lets players come back.</summary>
	[Property, Hide] public SpawnPoint Usual { get; set; }

	/// <summary>Whom it's for. Mounts can't share enums of their own, so it goes over the network as a number.</summary>
	[Property, ClientEditable, ShowIf( nameof( HasTeams ), true )] public Team Team { get => (Team)Side; set => Side = (int)value; }
	[Sync( SyncFlags.FromHost )] int Side { get; set; }

	/// <summary>The points of a game for someone, or none. Bots only start where they can walk.</summary>
	internal static Transform[] For( Scene scene, string game, Team team, bool walks, bool zombies = false ) =>
		scene.GetAllComponents<StartPoint>().Where( x => x.GameId == game && x.IsForZombies == zombies && (x.Team == Team.None || team == Team.None || x.Team == team) )
			.Select( x => x.Place ).Where( x => !walks || scene.NavMesh.GetClosestPoint( x.Position, WalkNear ) is not null ).ToArray();

	/// <summary>Where someone starts: at one of those that were placed, at one of the map's, or both.</summary>
	internal static Transform[] Mix( Transform[] placed, Transform[] others ) => placed.Length == 0 ? others : KeepsOthers ? [.. placed, .. others] : placed;

	// Whoever starts here stands upright, however it was put down
	Transform Place => new( WorldPosition, Rotation.FromYaw( WorldRotation.Yaw() ) );

	Color Tint => IsForZombies ? new Color( 0.45f, 0.8f, 0.3f ) : Team switch { Team.Allies => new Color( 0.3f, 0.55f, 1 ), Team.Axis => new Color( 1, 0.35f, 0.25f ), _ => Color.White };
	string Words => IsForZombies ? "Zombies" : !HasTeams ? "Players" : Team == Team.None ? "Anyone" : Team.ToString();

	protected override void OnUpdate()
	{
		if ( Usual.IsValid() ) (Usual.Enabled, Usual.Priority) = (Team == Team.None, KeepsOthers ? 0 : 1);
		if ( Application.IsDedicatedServer ) return;
		// Nobody wants to see these while they play
		bool shows = IWMount.Playing is null;
		if ( Renderer.IsValid() ) (Renderer.Enabled, Renderer.Tint) = (shows, Tint);
		if ( !Label.IsValid() ) return;
		Label.Enabled = shows;
		var text = Label.TextScope;
		(text.Text, text.TextColor) = (Words, Tint);
		Label.TextScope = text;
	}

	bool IPressable.CanPress( IPressable.Event e ) => HasTeams && IWMount.Playing is null;

	bool IPressable.Press( IPressable.Event e )
	{
		NextTeam();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => HasTeams && IWMount.Playing is null ? new IPressable.Tooltip( "Change Team", "groups", $"Spawn point for {Words.ToLowerInvariant()}" ) : null;

	[Rpc.Host]
	void NextTeam()
	{
		if ( IWMount.Playing is null ) Side = (Side + 1) % 3;
	}

	/// <summary>Puts such a point in the spawn menu.</summary>
	internal sealed class Prefab( string title, bool hasTeams, bool isForZombies ) : ResourceLoader<BaseGameMount>
	{
		PrefabFile _prefab;

		protected override object Load()
		{
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", Marker );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
				root.Tags.Add( "removable" );
				// Something to take hold of, but too low to be in anyone's way
				var plate = root.AddComponent<BoxCollider>();
				(plate.Center, plate.Scale) = (Vector3.Up, new Vector3( 32, 32, 2 ));
				var body = root.AddComponent<Rigidbody>();
				body.MotionEnabled = false;
				body.EnableImpactDamage = false;
				var point = root.AddComponent<StartPoint>();
				(point.GameId, point.HasTeams, point.IsForZombies) = (Host.Ident, hasTeams, isForZombies);
				if ( !isForZombies ) point.Usual = root.AddComponent<SpawnPoint>();
				point.Renderer = new GameObject( root, true, "Marker" ).AddComponent<ModelRenderer>();
				point.Renderer.Model = Model.Load( Marker );
				point.Renderer.RenderType = Sandbox.ModelRenderer.ShadowRenderType.Off;
				point.Label = new GameObject( root, true, "Label" ) { LocalPosition = Vector3.Up * LabelHigh }.AddComponent<TextRenderer>();
				point.Label.Billboard = TextRenderer.BillboardMode.YOnly;
				point.Label.Scale = 0.2f;
			}
			return _prefab = builder.Create();
		}

		protected override void Shutdown()
		{
			PrefabBuilder.Destroy( _prefab );
			_prefab = null;
			base.Shutdown();
		}
	}
}

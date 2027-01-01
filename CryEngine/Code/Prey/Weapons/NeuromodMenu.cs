using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.UI;
using Prey.Formats;
using Prey.Textures;

namespace Prey;

/// <summary>The game's own pictures for its menus, and of each Typhon as it's seen in what Morgan reads about them.</summary>
internal static class NeuromodPictures
{
	const string Menu = "Libs/UI/Textures/danielle_PDA/", Lore = "Libs/UI/Textures/danielle_lore/ui_lore_entry_";
	public const string Frame = "skill_frame", Chosen = "skill_frame_selection", Space = "lore_bg_01", Stars = "lore_bg_02", Lines = "deco_lines", Mod = "neuromod_graphic", Brain = "brain_04_00020", Edge = "lore_bg_gradient";

	static readonly Dictionary<string, Texture> made = new();
	static Task loading;

	public static Texture Of( string name ) => made.TryGetValue( name, out var texture ) && texture.IsValid() ? texture : null;
	public static string Whole( TyphonKind kind ) => $"{kind.Id}|whole";
	public static string Small( TyphonKind kind ) => $"{kind.Id}|small";

	public static Task Load( PreyGameMount host )
	{
		if ( loading is null || loading.IsCompleted && Of( Frame ) is null )
			loading = LoadAll( host );
		return loading;
	}

	static async Task LoadAll( PreyGameMount host )
	{
		var wanted = new[] { Frame, Chosen, Space, Stars, Lines, Mod, Brain, Edge }.Select( x => (Name: x, Path: $"{Menu}{x}.dds", Kind: (TyphonKind)null) )
			.Concat( NeuromodMenu.Offered.Select( x => (Name: x.Id, Path: $"{Lore}{x.Id}_completed.dds", Kind: x) ) );
		foreach ( var part in wanted.Chunk( 6 ) )
		{
			var read = await GameTask.WhenAll( part.Select( x => GameTask.RunInThreadAsync( () => (x.Name, x.Kind, Picture: Read( host, x.Path, x.Kind is not null )) ) ) );
			await GameTask.MainThread();
			foreach ( var (name, kind, picture) in read )
			{
				if ( picture is null )
					continue;
				if ( kind is null )
				{
					Make( name, picture );
					continue;
				}
				Make( Whole( kind ), picture );
				Make( Small( kind ), Portrait( picture ) );
			}
		}
	}

	static void Make( string name, Pixels picture )
		=> made[name] = Texture.Create( picture.Width, picture.Height ).WithName( $"mount://{PreyGameMount.Id}/menu/{name}.vtex" ).WithData( picture.Data ).Finish();

	/// <param name="dark">It's painted black on nothing, and could do with some light.</param>
	static Pixels Read( PreyGameMount host, string path, bool dark )
	{
		if ( DdsFile.Read( host.Files.Read, path, 1024 ) is not { } file || Pixels.From( file )?.Clear( file ) is not { } picture )
			return null;
		for ( int i = 0; dark && i < picture.Data.Length; i++ )
		{
			if ( i % 4 != 3 )
				picture.Data[i] = (byte)Math.Min( MathF.Pow( picture.Data[i] / 255f, 0.72f ) * 300, 255 );
		}
		return picture;
	}

	/// <summary>All there is of one, in a small square.</summary>
	static Pixels Portrait( Pixels from )
	{
		int left = from.Width, right = 0, top = from.Height, bottom = 0;
		for ( int y = 0; y < from.Height; y++ )
		{
			for ( int x = 0; x < from.Width; x++ )
			{
				if ( from.Data[(y * from.Width + x) * 4 + 3] < 110 )
					continue;
				(left, right, top, bottom) = (Math.Min( left, x ), Math.Max( right, x ), Math.Min( top, y ), Math.Max( bottom, y ));
			}
		}
		const int Size = 128;
		var result = new Pixels( Size, Size );
		if ( right <= left || bottom <= top )
			return result;
		// The upper part of the tall ones, where their heads are
		float across = MathF.Max( right - left, MathF.Min( bottom - top, (right - left) * 1.25f ) ), step = across / Size;
		float x0 = (left + right - across) / 2, y0 = bottom - top > across ? top : (top + bottom - across) / 2;
		for ( int y = 0; y < Size; y++ )
		{
			for ( int x = 0; x < Size; x++ )
			{
				float r = 0, g = 0, b = 0, a = 0;
				int n = Math.Max( (int)MathF.Ceiling( step ), 1 );
				for ( int i = 0; i < n * n; i++ )
				{
					int px = (int)(x0 + (x + (i % n + 0.5f) / n) * step), py = (int)(y0 + (y + (i / n + 0.5f) / n) * step);
					if ( px < 0 || py < 0 || px >= from.Width || py >= from.Height )
						continue;
					int at = (py * from.Width + px) * 4;
					float solid = from.Data[at + 3];
					(r, g, b, a) = (r + from.Data[at] * solid, g + from.Data[at + 1] * solid, b + from.Data[at + 2] * solid, a + solid);
				}
				int to = (y * Size + x) * 4;
				if ( a > 0 )
					(result.Data[to], result.Data[to + 1], result.Data[to + 2]) = ((byte)(r / a), (byte)(g / a), (byte)(b / a));
				result.Data[to + 3] = (byte)(a / (n * n));
			}
		}
		return result;
	}
}

/// <summary>Where one picks which Typhon to be, laid out as Prey has its neuromods.</summary>
internal sealed class NeuromodMenu : Panel
{
	/// <summary>Under one heading, with what there is to say about each.</summary>
	sealed record Row( string Title, params (string Id, string About)[] Ones );

	static readonly Row[] rows =
	{
		new( "MIMIC",
			("mimic", "Small, fast and never quite itself. It can pass for anything that's lying about, and four of them come of one body."),
			("mimicelite", "A Mimic that has fed well. It hits more than twice as hard, and takes a good deal more to put down.") ),
		new( "PHANTOM",
			("phantom", "What a Weaver makes of the dead. It is somewhere else before anyone has turned around, and throws raw force."),
			("phantomthermal", "It burns without being used up. Whoever comes near it burns as well, and Mimics around it catch fire when they're told to."),
			("phantomvoltaic", "Lightning jumps from it to all who come close. Machines go out, and lights around it don't hold steady."),
			("phantometheric", "It parts into two, and what it leaves behind in the air is no good to breathe.") ),
		new( "HIGHER TYPHON",
			("poltergeist", "Nobody sees it. What they do see is that things fly at them, and that they no longer stand on the floor."),
			("weaver", "It spins coral, lets swarms of cystoids go, and has the dead get up again as Phantoms. A shield takes the first hit."),
			("telepath", "Those whose minds it takes do as it wants. When it gathers itself, it's best to be out of its sight."),
			("technopath", "What the Telepath is to people, this is to machines. Turrets float about it, and guard it."),
			("nightmare", "It was made to hunt one person. It's as tall as a house, and the sight of it alone is hard to bear.") ),
	};

	/// <summary>All that there is to choose from, as far as the game is all there.</summary>
	internal static readonly TyphonKind[] Offered = rows.SelectMany( x => x.Ones ).Select( x => TyphonKind.Get( x.Id ) ).Where( x => x is not null ).ToArray();
	static string About( TyphonKind kind ) => rows.SelectMany( x => x.Ones ).First( x => x.Id == kind.Id ).About;

	Action<TyphonKind> installs;
	Action closes, moves;
	GameObject screen;
	StandsStill still;
	TyphonKind chosen;
	RealTimeSince opened;
	readonly Dictionary<TyphonKind, Panel> nodes = new();
	Panel details, picture;
	readonly List<(Panel On, string Picture)> waiting = new();

	/// <param name="moves">Something else has been looked at.</param>
	internal static NeuromodMenu Open( Scene scene, Action<TyphonKind> installs, Action closes, Action moves )
	{
		if ( Application.IsHeadless )
			return null;
		var go = scene.CreateObject( true );
		go.Name = "Neuromod menu";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var on = go.AddComponent<ScreenPanel>();
		on.ZIndex = 300;
		var menu = new NeuromodMenu { screen = go, installs = installs, closes = closes, moves = moves };
		if ( scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy ) is { } player )
			menu.still = StandsStill.Make( player );
		menu.Parent = on.GetPanel();
		menu.Build();
		return menu;
	}

	internal void Close()
	{
		still?.End();
		still = null;
		if ( screen.IsValid() )
			screen.Destroy();
	}

	Panel Put( Panel on, string look, string text = null, string picture = null )
	{
		Panel made = text is null ? new Panel() : new Label( text );
		foreach ( var name in look.Split( ' ' ) )
			made.AddClass( name );
		made.Parent = on;
		if ( picture is not null )
			Paint( made, picture );
		return made;
	}

	void Paint( Panel on, string picture )
	{
		if ( NeuromodPictures.Of( picture ) is { } there )
			on.Style.SetBackgroundImage( there );
		else
			waiting.Add( (on, picture) );
	}

	void Build()
	{
		opened = 0;
		AddClass( "neuromods" );
		StyleSheet.Parse( Looks );
		Put( this, "stars", null, NeuromodPictures.Stars );
		Put( this, "shade" );
		Put( this, "lines", null, NeuromodPictures.Lines );

		var head = Put( this, "head" );
		Put( head, "brain", null, NeuromodPictures.Brain );
		var titles = Put( head, "titles" );
		Put( titles, "over", "TRANSTAR  /  NEUROMODS" );
		Put( titles, "title", "TYPHON" );
		var have = Put( head, "have" );
		Put( have, "mod", null, NeuromodPictures.Mod );
		var count = Put( have, "count" );
		Put( count, "number", "1" );
		Put( count, "unit", "NEUROMOD" );

		var body = Put( this, "body" );
		var list = Put( body, "list" );
		foreach ( var row in rows )
		{
			var group = Put( list, "group" );
			Put( group, "heading", row.Title );
			var line = Put( group, "line" );
			foreach ( var (id, _) in row.Ones )
			{
				if ( Offered.FirstOrDefault( x => x.Id == id ) is not { } kind || PreyGameMount.Current?.Files.Exists( kind.CharacterPath ) != true )
					continue;
				var node = nodes[kind] = Put( line, "node" );
				var ring = Put( node, "ring" );
				Put( ring, "sky", null, NeuromodPictures.Space );
				Put( ring, "face", null, NeuromodPictures.Small( kind ) );
				Put( ring, "frame", null, NeuromodPictures.Frame );
				Put( ring, "chosen", null, NeuromodPictures.Chosen );
				Put( node, "name", kind.Title );
				node.AddEventListener( "onclick", () => Choose( kind ) );
				node.AddEventListener( "ondoubleclick", () => Install( kind ) );
				node.AddEventListener( "onmouseover", () => moves?.Invoke() );
			}
		}
		details = Put( body, "details" );

		var foot = Put( this, "foot" );
		Put( foot, "hint", "LEFT MOUSE   SELECT" );
		Put( foot, "hint button", "ESC OR RIGHT MOUSE   CLOSE" ).AddEventListener( "onclick", () => closes?.Invoke() );
		Put( foot, "warning", "TYPHON MATERIAL. THIS NEUROMOD IS USED UP WHEN IT IS INSTALLED." );
		if ( nodes.Count > 0 )
			Choose( nodes.Keys.First() );
	}

	internal void Choose( TyphonKind kind )
	{
		if ( chosen == kind )
			return;
		chosen = kind;
		foreach ( var (which, node) in nodes )
			node.SetClass( "on", which == kind );

		details.DeleteChildren( true );
		var painting = Put( details, "painting" );
		Put( painting, "space", null, NeuromodPictures.Space );
		picture = Put( painting, "picture", null, NeuromodPictures.Whole( kind ) );
		Put( painting, "edge" );
		var text = Put( details, "text" );
		Put( text, "kind", rows.First( x => x.Ones.Any( y => y.Id == kind.Id ) ).Title );
		Put( text, "what", kind.Title.ToUpperInvariant() );
		Put( text, "about", About( kind ) );
		Bar( text, "HEALTH", MathF.Sqrt( kind.Health / 1000 ), $"{MathF.Max( kind.Health, kind.Suicidal ? 0 : 100 ):0}" );
		Bar( text, "SPEED", kind.Gait == Gait.Still ? 0 : kind.PlaySprint / 13, kind.Gait == Gait.Still ? "NONE" : $"{kind.PlaySprint:0.#} M/S" );
		Put( text, "heading", "ABILITIES" );
		foreach ( var control in kind.Controls )
			Able( text, control.Key, control.Label );
		if ( kind.Mimics )
			Able( text, "R", "turn into what you look at" );
		if ( kind.Lurks )
			Able( text, "2", "crouch, and wait for someone" );
		if ( kind.Unseen )
			Able( text, "R", "be seen, or not" );
		if ( kind.Shield )
			Able( text, "R", "call other Typhon" );
		Put( text, "gap" );
		var button = Put( text, "install" );
		Put( button, "says", "INSTALL NEUROMOD" );
		Put( button, "costs", "1" );
		button.AddEventListener( "onclick", () => Install( kind ) );
	}

	void Bar( Panel on, string title, float full, string says )
	{
		var bar = Put( on, "bar" );
		Put( bar, "of", title );
		var all = Put( bar, "all" );
		Put( all, "full" ).Style.Width = Length.Percent( Math.Clamp( full, 0.02f, 1 ) * 100 );
		Put( bar, "much", says );
	}

	void Able( Panel on, string key, string does )
	{
		var able = Put( on, "able" );
		Put( able, "key", key.ToUpperInvariant() );
		Put( able, "does", does.Substring( 0, 1 ).ToUpperInvariant() + does.Substring( 1 ) );
	}

	void Install( TyphonKind kind )
	{
		// Not by the click that opened it
		if ( opened > 0.25f )
			installs?.Invoke( kind );
	}

	protected override void OnRightClick( MousePanelEvent e )
	{
		e.StopPropagation();
		if ( opened > 0.25f )
			closes?.Invoke();
	}

	public override void Tick()
	{
		base.Tick();
		SetClass( "open", opened > 0.02f );
		for ( int i = waiting.Count - 1; i >= 0; i-- )
		{
			var (on, name) = waiting[i];
			if ( on.IsValid() && NeuromodPictures.Of( name ) is not { } )
				continue;
			if ( on.IsValid() )
				on.Style.SetBackgroundImage( NeuromodPictures.Of( name ) );
			waiting.RemoveAt( i );
		}
		if ( picture.IsValid() )
			picture.Style.Set( "transform", $"translateY( {MathF.Sin( RealTime.Now * 0.9f ) * 7:0.0}px ) scale( {1.02f + 0.015f * MathF.Sin( RealTime.Now * 0.6f ):0.000} )" );
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			closes?.Invoke();
		}
	}

	/// <summary>In the colours of the game's own menu.</summary>
	const string Looks = """
.neuromods { position: absolute; left: 0; top: 0; right: 0; bottom: 0; flex-direction: column; pointer-events: all; cursor: default; font-family: Inter; color: #cccccc; opacity: 0; transition: opacity 0.18s ease-out; }
.neuromods.open { opacity: 1; }
.neuromods .stars { position: absolute; left: 0; top: 0; right: 0; bottom: 0; background-size: cover; background-position: center; opacity: 0.35; }
.neuromods .shade { position: absolute; left: 0; top: 0; right: 0; bottom: 0; background-color: rgba( 3, 14, 24, 0.86 ); }
.neuromods .lines { position: absolute; left: -120px; bottom: -180px; width: 900px; height: 900px; background-size: contain; background-repeat: no-repeat; opacity: 0.16; }
.neuromods .head { height: 150px; flex-shrink: 0; flex-direction: row; align-items: center; padding: 0 70px; background-color: rgba( 0, 0, 0, 0.55 ); border-bottom: 1px solid rgba( 116, 157, 175, 0.45 ); }
.neuromods .brain { width: 190px; height: 142px; background-size: contain; background-repeat: no-repeat; background-position: center; mix-blend-mode: lighten; opacity: 0.9; }
.neuromods .titles { flex-direction: column; flex-grow: 1; margin-left: 26px; }
.neuromods .over { font-size: 20px; letter-spacing: 3px; color: #749daf; }
.neuromods .title { font-size: 76px; font-weight: 200; letter-spacing: 6px; line-height: 80px; color: #d5e6ec; }
.neuromods .have { flex-direction: row; align-items: center; }
.neuromods .mod { width: 84px; height: 84px; background-size: contain; background-repeat: no-repeat; background-position: center; background-image-tint: #ffcc33; opacity: 0.9; }
.neuromods .count { flex-direction: column; margin-left: 18px; }
.neuromods .number { font-size: 50px; font-weight: 300; line-height: 50px; color: #ffcc33; }
.neuromods .unit { font-size: 17px; letter-spacing: 2px; color: #749daf; }

.neuromods .body { flex-grow: 1; flex-shrink: 1; flex-direction: row; padding: 26px 70px 18px 70px; }
.neuromods .list { flex-direction: column; justify-content: space-between; flex-grow: 1; flex-shrink: 1; margin-right: 44px; }
.neuromods .group { flex-direction: column; }
.neuromods .heading { font-size: 20px; letter-spacing: 3px; color: #749daf; padding-bottom: 5px; margin-bottom: 10px; border-bottom: 1px solid rgba( 116, 157, 175, 0.28 ); }
.neuromods .line { flex-direction: row; }
.neuromods .node { position: relative; width: 156px; flex-direction: column; align-items: center; cursor: pointer; }
.neuromods .ring { position: relative; width: 112px; height: 112px; transition: transform 0.12s ease-out; }
.neuromods .sky { position: absolute; left: 13px; top: 13px; width: 86px; height: 86px; border-radius: 43px; background-size: cover; background-position: center; opacity: 0.75; }
.neuromods .face { position: absolute; left: 14px; top: 14px; width: 84px; height: 84px; border-radius: 42px; background-size: contain; background-repeat: no-repeat; background-position: center; }
.neuromods .frame { position: absolute; left: 4px; top: 4px; width: 104px; height: 104px; background-size: contain; background-image-tint: #749daf; }
.neuromods .chosen { position: absolute; left: 0; top: 0; width: 112px; height: 112px; background-size: contain; background-image-tint: #ffcc33; opacity: 0; }
.neuromods .name { font-size: 18px; margin-top: 5px; color: #9fb6c0; text-align: center; white-space: nowrap; }
.neuromods .node:hover .ring { transform: scale( 1.07 ); }
.neuromods .node:hover .frame { background-image-tint: #ffffff; }
.neuromods .node:hover .name { color: #ffffff; }
.neuromods .node:hover .sky { opacity: 1; }
.neuromods .node.on .chosen { opacity: 1; }
.neuromods .node.on .frame { opacity: 0; }
.neuromods .node.on .name { color: #ffcc33; }

.neuromods .details { width: 960px; flex-shrink: 0; flex-direction: row; background-color: rgba( 7, 32, 56, 0.72 ); border: 1px solid rgba( 116, 157, 175, 0.35 ); }
.neuromods .painting { position: relative; width: 400px; flex-shrink: 0; overflow: hidden; background-color: #000; }
.neuromods .space { position: absolute; left: 0; top: 0; right: 0; bottom: 0; background-size: cover; background-position: center; opacity: 0.8; }
.neuromods .picture { position: absolute; left: 0; top: 0; right: 0; bottom: 0; background-size: contain; background-repeat: no-repeat; background-position: center; }
.neuromods .edge { position: absolute; left: 0; top: 0; right: 0; bottom: 0; box-shadow: inset 0 0 70px rgba( 0, 0, 0, 0.9 ); }
.neuromods .text { flex-grow: 1; flex-shrink: 1; flex-direction: column; padding: 26px 32px; }
.neuromods .kind { font-size: 18px; letter-spacing: 3px; color: #749daf; }
.neuromods .what { font-size: 44px; font-weight: 300; line-height: 52px; color: #ffffff; margin-bottom: 8px; }
.neuromods .about { font-size: 20px; line-height: 28px; color: #cccccc; margin-bottom: 18px; white-space: normal; }
.neuromods .bar { flex-direction: row; align-items: center; margin-bottom: 9px; }
.neuromods .of { width: 100px; flex-shrink: 0; font-size: 17px; letter-spacing: 2px; color: #749daf; }
.neuromods .all { flex-grow: 1; height: 8px; background-color: rgba( 0, 0, 0, 0.55 ); }
.neuromods .full { height: 8px; background-color: #3399cc; }
.neuromods .much { width: 110px; flex-shrink: 0; font-size: 17px; text-align: right; color: #ffffff; justify-content: flex-end; }
.neuromods .text .heading { margin-top: 16px; }
.neuromods .able { flex-direction: row; align-items: flex-start; margin-bottom: 7px; }
.neuromods .key { width: 128px; flex-shrink: 0; font-size: 16px; line-height: 24px; color: #ffcc33; }
.neuromods .does { flex-shrink: 1; font-size: 18px; line-height: 24px; color: #cccccc; white-space: normal; }
.neuromods .gap { flex-grow: 1; }
.neuromods .install { height: 66px; flex-shrink: 0; flex-direction: row; align-items: center; justify-content: space-between; padding: 0 24px; cursor: pointer; background-color: rgba( 255, 204, 51, 0.12 ); border: 2px solid #ffcc33; }
.neuromods .says { font-size: 23px; letter-spacing: 3px; color: #ffcc33; }
.neuromods .costs { font-size: 32px; font-weight: 300; color: #ffcc33; }
.neuromods .install:hover { background-color: #ffcc33; }
.neuromods .install:hover .says { color: #06141f; }
.neuromods .install:hover .costs { color: #06141f; }

.neuromods .foot { height: 58px; flex-shrink: 0; flex-direction: row; align-items: center; padding: 0 70px; background-color: rgba( 0, 0, 0, 0.55 ); }
.neuromods .hint { font-size: 17px; letter-spacing: 1px; color: #9fb6c0; margin-right: 44px; }
.neuromods .button { cursor: pointer; }
.neuromods .button:hover { color: #ffffff; }
.neuromods .warning { font-size: 17px; letter-spacing: 1px; color: #cc4433; margin-left: auto; }
""";
}

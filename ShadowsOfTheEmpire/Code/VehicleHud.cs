using Sandbox;
using System;
using System.IO;
using System.Buffers.Binary;

namespace ShadowsOfTheEmpire;

// One decoded PC bank per mounted installation. No players, targets or timers retained.
internal sealed partial class VehicleHud
{
	readonly BossHud.Glyph[] numbers;
	readonly Texture[] sprites = new Texture[71];
	readonly Texture pilotLeft, pilotRight;
	internal Texture RaceSprite( int id ) => sprites[id];
	internal readonly record struct Glyph( Texture Image, int Advance, int X, int Y );
	const string Letters = "Misel: Loadng012345GSht!Twcb.HrpfNYuRCDyEO6789ABFIJKPQUVWXZjkqvxz,-'?_m";
	readonly Glyph[] font = new Glyph[Letters.Length], outline = new Glyph[Letters.Length];
	const int Bias = 0x401c00;

	static int U( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data[at..] );
	static int I( ReadOnlySpan<byte> data, int at ) => BinaryPrimitives.ReadInt32LittleEndian( data[at..] );
	static void Check( bool valid )
	{
		if ( !valid ) throw new InvalidDataException( "Invalid vehicle HUD bank" );
	}
	static Texture Image( string name, int w, int h, Color32[] pixels ) =>
		Texture.Create( w,h,ImageFormat.RGBA8888 ).WithName( $"sote/vehiclehud/{name}" ).WithData( pixels ).Finish();

	internal static Color32[] ReadTiles( Stream file, int id, byte[] buffer, out int w, out int h )
	{
		Span<byte> header = stackalloc byte[40];
		Check( id is >= 0 and <= 70 );
		file.Position = 0x6f2be0-Bias+id*4;
		file.ReadExactly( header[..4] );
		file.Position = PcPictures.DataOffset( I(header,0), header.Length );
		file.ReadExactly( header );
		w=U(header,4); h=U(header,6);
		int count=U(header,28);
		// Sprite 44 is CI8. Its neighboring cockpit pieces are CI4 even
		// though all seven have the same 0xa60 draw flags.
		Check( header[33] == (id==44 ? 1 : 0) );
		Check( (w is >0 and <=256 || id==29 && w==416 || id==44 && w==320) &&
			h is >0 and <=237 && count is >0 and <=32 );
		return ReadSprite( file, header, Bias, buffer );
	}

	// The executable HUD and DATA02 selector share the same tiled sprite format.
	internal static Color32[] ReadSprite( Stream file, Span<byte> header, int bias, byte[] buffer, bool selector = false )
	{
		int w=U(header,4), h=U(header,6), count=U(header,28), table=I(header,36);
		bool ci8=header[33]==1;
		var pixels = new Color32[w*h];
		int Offset( int address, int length ) => selector ? address - bias : PcPictures.DataOffset( address, length );
		table = Offset( table, count * 8 );
		file.Position = Offset( I(header,24), ci8 ? 512 : 32 );
		var palette = new Color32[ci8?256:16];
		file.ReadExactly( buffer.AsSpan(0,palette.Length*2) );
		for ( int i=0; i<palette.Length; i++ )
		{
			int c=U(buffer,i*2);
			palette[i]=new Color32( Expand(c>>11),Expand(c>>6),Expand(c>>1),(byte)((c&1)*255) );
		}
		int ox=0, oy=0, rowHeight=0;
		long next = file.Position;
		for ( int tile=0; tile<count; tile++ )
		{
			file.Position=table+tile*8;
			file.ReadExactly( header[..8] );
			int tw=U(header,0), th=U(header,2);
			if ( selector && (tw != Math.Min( 64, w-ox ) || th != Math.Min( 32, h-oy ) || I(header,4) != next+bias) )
				throw new InvalidDataException( "Invalid selector tile" );
			Check( tw is 11 or 21 or 32 or 64 && th is >0 and <=32 && ox+tw<=w && oy+th<=h );
			if ( ox == 0 ) rowHeight = th;
			Check( th == rowHeight );
			int row = ci8 ? (tw+7)/8*8 : ((tw+15)/16)*8;
			file.Position = Offset( I(header,4), row * th );
			file.ReadExactly( buffer.AsSpan(0,row*th) );
			next = file.Position;
			for ( int y=0;y<th;y++ )
			for ( int x=0;x<tw;x++ )
			{
				int b=buffer[(y*row+(ci8?x:x/2))^((y&1)*4)];
				pixels[(oy+y)*w+ox+x]=palette[ci8?b:(b>>(4-4*(x&1)))&15];
			}
			ox+=tw;
			if ( ox==w ){ ox=0; oy+=th; }
		}
		Check( ox==0 && oy==h );
		return pixels;
	}

	internal VehicleHud( Stream file )
	{
		Span<byte> header = stackalloc byte[40];
		var buffer = new byte[4096];
		foreach ( int id in new[]{1,2,4,6,28,29,30,31,32,33,34,35,36,37,38,39,40,41,42,44,45,46,47,48,49,50,70} )
		{
			var pixels = ReadTiles( file, id, buffer, out int w, out int h );
			if ( id!=30 ) sprites[id]=Image( $"sprite{id}",w,h,pixels );
			else
			{
				// DATA06/29 slots 20..23, flip flags 0,2,4,6. Exclude the
				// 25 transparent padding columns before mirroring the quadrant.
				Check( w==224 && h==237 );
				const int half=199;
				var frame=new Color32[half*2*h*2];
				for ( int y=0;y<h*2;y++ )
				for ( int x=0;x<half*2;x++ )
					frame[y*half*2+x]=pixels[(y<h?y:2*h-1-y)*w+(x<half?x:2*half-1-x)];
				sprites[id]=Image("turret",half*2,h*2,frame);
				pilotLeft=Image("pilotLeft",w,h,pixels);
				for ( int y=0;y<h;y++ ) Array.Reverse(pixels,y*w,w);
				pilotRight=Image("pilotRight",w,h,pixels);
			}
		}
		numbers = BossHud.ReadFonts( file, "0123456789%" );
		ReadFont( file, Letters, outline, font, "" );
	}

	internal static void ReadFont( Stream file, string letters, Glyph[] outline, Glyph[] font, string prefix )
	{
		Span<byte> header = stackalloc byte[16];
		var buffer = new byte[4096];
		file.Position=0x4bd148-0x401a00;
		file.ReadExactly( buffer );
		for ( int i=0;i<letters.Length;i++ )
		{
			file.Position=0x4bd148-0x401a00+4100+(letters[i]-32)*14;
			file.ReadExactly( header[..16] );
			int advance=U(header,2), x=U(header,8), y=U(header,10), w=U(header,12), h=U(header,14);
			if ( letters[i]==' ' ){ outline[i]=new Glyph(null,advance,0,0); if ( font != null ) font[i]=outline[i]; continue; }
			Check( w>0 && h>0 && x+w<=64 && y+h<=128 );
			var face=new Color32[w*h];
			int stride=w+2;
			var border=new Color32[stride*(h+2)];
			for ( int j=0;j<face.Length;j++ )
			{
				int p=(y+j/w)*64+x+j%w;
				int alpha=(buffer[p/2]>>(4-4*(p&1)))&15;
				if ( alpha==0 ) continue;
				int at=(j/w+1)*stride+j%w+1;
				for ( int a=-1;a<=1;a++ )
				for ( int b=-1;b<=1;b++ )
					if ( border[at+a*stride+b].a==0 ) border[at+a*stride+b]=new Color32(49,49,49,255);
				border[at]=face[j]=new Color32(255,255,255,(byte)(alpha*17));
			}
			int dx=-(short)U(header,6), dy=-(short)U(header,4);
			if ( font != null ) font[i]=new Glyph(Image($"{prefix}font{i}",w,h,face),advance,dx,dy);
			outline[i]=new Glyph(Image($"{prefix}outline{i}",stride,h+2,border),advance,dx-1,dy-1);
		}
	}

	static byte Expand( int c ) => (byte)((c&31)*255/31);
	static Color Tint( int r,int g,int b,int a ) => new Color32((byte)r,(byte)g,(byte)b,(byte)a);
	static Color HealthTint( float fraction,int alpha )
	{
		int green=(int)(510*Math.Clamp(fraction,0,1));
		return Tint(Math.Min(255,510-green),Math.Min(255,green),0,alpha);
	}

	internal static void Draw( Component owner, float fraction, bool turret=false, bool pilot=false )
	{
		if ( fraction<=0 || ConsoleSystem.GetValue("sandbox.hud_draw","True")=="False" ) return;
		if ( Sandbox.Mounting.Directory.Get("sote") is not GameMount mount ) return;
		using var painter=owner.Scene.Camera.BeginHud();
		mount.Instruments().Paint(painter,owner,fraction,turret,pilot);
	}

	void Paint( Painter painter, Component owner, float fraction, bool turret, bool pilot )
	{
		float scale=painter.Bounds.Height/240f, left=(painter.Bounds.Width-320*scale)/2;
		float sx=pilot?painter.Bounds.Width/320f:scale;
		if ( pilot ) left=0;
		void DrawAt( Painter painter, Texture image,float x,float y,Color tint ) =>
			painter.Texture(image,new Rect(left+x*sx,y*scale,image.Width*sx,image.Height*scale),tint);
		void Sprite( Painter painter, int id,float x,float y,Color tint ) => DrawAt(painter,sprites[id],x,y,tint);
		void Label( Painter painter, string text,int center,int y,Color tint,bool outlined )
		{
			var bank=outlined?outline:font;
			int width=0;
			foreach ( char ch in text ) width+=bank[Letters.IndexOf(ch)].Advance;
			int x=center-width/2;
			foreach ( char ch in text )
			{
				var glyph=bank[Letters.IndexOf(ch)];
				if ( glyph.Image!=null ) DrawAt(painter,glyph.Image,x+glyph.X,y+glyph.Y,tint);
				x+=glyph.Advance;
			}
		}

		bool snow=owner is Snowspeeder;
		int rx=snow?240:245, ry=snow?176:20;
		int ox=0,oy=0;
		if ( pilot )
		{
			// DATA03 474791/474AA8 and DATA30 418120. Panel motion is
			// in virtual pixels. The sight stays fixed as the hull banks.
			var angles=owner.WorldRotation.Angles();
			float roll=angles.roll, pitch=-angles.pitch;
			int light=Math.Clamp(255-2*Math.Abs((int)roll)-4*Math.Abs((int)pitch),96,255);
			if ( roll>90 ) roll=180-roll;
			if ( roll< -90 ) roll=-180-roll;
			ox=(int)(Math.Clamp(-roll*(snow?1.5f:.5f),snow?-100:-40,snow?100:40)+.5f);
			oy=(int)(Math.Clamp(pitch*(snow?2:.5f),-20,snow?6:40)+.5f);
			if ( snow )
			{
				ReadOnlySpan<int> xs=[-5,291,-63,315,-105,84,152], ys=[152,-7,-7,203,203,-7,-7];
				for ( int i=0;i<7;i++ ) Sprite(painter,44+i,ox+xs[i],oy+ys[i],Tint(light,light,light,255));
				rx=ox+168; ry=oy+177;
				if ( fraction<=.25f ) Sprite(painter,70,ox+268,oy+194,Tint(255,255,255,(int)((1-Time.Now*2%1)*255)));
			}
			else
			{
				float sun=MathF.Sin(angles.yaw*MathF.PI/180);
				Color Side(float direction)
				{
					int c=(int)(light*Math.Min(.9f,.3f+.35f*(1+direction)));
					return Tint(c,c,c,255);
				}
				DrawAt(painter,pilotLeft,ox-36,oy-73,Side(sun));
				DrawAt(painter,pilotRight,ox+138,oy-73,Side(-sun));
				int c=(int)(light*.6f);
				Sprite(painter,29,ox-36,oy+164,Tint(c,c,c,255));
				rx=ox+209; ry=oy+180;
			}
			Sprite(painter,snow?6:28,151,111,Tint(0,255,0,snow?255:100));
		}
		if ( owner is Outrider ship )
		{
			if ( turret )
			{
				var frame=sprites[30];
				float width=Math.Max(frame.Width*scale,painter.Bounds.Width);
				float height=width*frame.Height/frame.Width;
				painter.Texture(frame,new Rect((painter.Bounds.Width-width)/2,(painter.Bounds.Height-height)/2,width,height),Color.White);
			}
			Sprite(painter,31,pilot?ox+37:21,pilot?oy+185:184,HealthTint(fraction,pilot?255:200));
			if ( ship.HitAlpha > 0 )
			{
				var yellow = Tint( 255,255,0,ship.HitAlpha );
				Label( painter, ship.HitKind switch { 1 => "Reactor Core", 100 => "Star Destroyer", _ => "Turret" },
					160,190,yellow,true );
				var value = ship.HitPercent;
				if ( value < 0 ) Label( painter, "DESTROYED",160,200,yellow,true );
				else
				{
					// ~f3 uses the numeric atlas, including the percent sign.
					Span<int> digits = stackalloc int[4];
					int first = 3, width = numbers[10].Advance;
					digits[3] = 10;
					do
					{
						digits[--first] = value % 10;
						width += numbers[digits[first]].Advance;
						value /= 10;
					} while ( value > 0 );
					int x = 160 - width / 2;
					foreach ( int index in digits[first..] )
					{
						var glyph = numbers[index];
						DrawAt( painter,glyph.Image,x+glyph.X,200+glyph.Y,yellow );
						x += glyph.Advance;
					}
				}
			}
			if ( ship.Missiles>0 )
				Label(painter,Counts[ship.Missiles],pilot?ox+69:53,pilot?oy+175:174,Tint(0,255,0,128),false);
			else
			{
				float remaining=ship.RefillTicks/60f;
				int red=(int)(remaining*255/30);
				Label(painter,"Missiles Loading",160,214,Tint(red,255-red,0,(int)((remaining*2%1)*255)),true);
			}
		}
		else if ( owner is Snowspeeder speeder )
		{
			Sprite(painter,42,pilot?ox+30:25,pilot?oy+194:182,HealthTint(fraction,pilot?255:128));
			if ( speeder.TowMessageLeft>0 )
			{
				var yellow=Tint(255,255,0,(int)(Math.Min(1,speeder.TowMessageLeft)*255));
				Label(painter,speeder.TowLost?"You lost the tow cable.":"Good Shot! Tow cable attached.",160,50,yellow,true);
				if ( !speeder.TowLost ) Label(painter,Harpoons[speeder.Harpoons],160,63,yellow,true);
			}
		}
		Sprite(painter,snow?40:41,rx,ry,Tint(0,128,255,snow?(pilot?255:128):200));
		int dots=0;
		int sectors=0;
		var origin=owner.WorldPosition;
		var camera=owner.Scene.Camera;
		var yaw=Rotation.FromYaw(owner.WorldRotation.Yaw());
		var rightAxis=yaw.Right;
		var forwardAxis=yaw.Forward;
		// 475BE1–475C46 considers every contact in sector zero, including
		// those beyond the eight displayed dots. The first exact tie wins.
		Component selected = null;
		float best = float.MaxValue;
		bool Complete() => dots==8 && !snow;
		void Mark( Painter painter, Component contact, Vector3 point,bool vehicle )
		{
			// Hoth maps planar distance, Stft maps the projected view.
			float dx,dy;
			bool behind=false;
			if ( snow )
			{
				var delta=point-origin;
				float right=delta.Dot(rightAxis), forward=delta.Dot(forwardAxis);
				dx=right*.03f/PcMeshes.Scale;
				dy=-forward*.03f/PcMeshes.Scale;
				if ( forward > 0 || sectors!=255 )
				{
					float angle=MathF.Atan2(right,forward);
					int sector=((int)MathF.Floor(angle*4/MathF.PI+.5f))&7;
					sectors|=1<<sector;
					// Spdr wingmen never submit a PC ping (410D80).
					if ( sector==0 && forward>0 && Math.Abs(angle)<best && contact is not HothWing )
					{
						best=Math.Abs(angle);
						selected=contact;
					}
				}
			}
			else
			{
				var screen=camera.PointToScreenNormal(point,out behind);
				dx=(screen.x-.5f)*painter.Bounds.Width/sx*.05f;
				dy=(screen.y-.5f)*12;
			}
			if ( !behind && dx*dx+dy*dy<400 && dots<8 )
			{
				Sprite(painter,4,rx+20+(int)dx,ry+20+(int)dy,vehicle?Tint(0,128,255,255):Tint(255,128,0,255));
				dots++;
			}
		}
		foreach ( var item in owner.Scene.GetAllComponents<Component.IDamageable>() )
		{
			// Only Hoth still needs contacts beyond the eight dots for its sector arrows.
			if ( Complete() ) break;
			if ( item is not Component target || !target.Active || target.GameObject==owner.GameObject || item.Health<=0 ) continue;
			if ( target is Outrider or Swoop or Snowspeeder )
			{
				if ( ImperialTargets.Hostile(target) ) Mark(painter,target,target.WorldPosition,true);
			}
			else if ( target is EchoCombat or ProbeDroid or EchoTripod ||
				(target.Tags.Has("npc") && !target.Tags.Has("friendly") && target is not HothZone and not EchoZone) )
				Mark(painter,target,ImperialTargets.Center(target),false);
		}
		if ( !Complete() ) foreach ( var walker in owner.Scene.GetAllComponents<HothWalker>() )
		{
			if ( Complete() ) break;
			if ( walker.Active && walker.Health>0 ) Mark(painter,walker,walker.WorldPosition,false);
		}
		if ( !Complete() ) foreach ( var walker in owner.Scene.GetAllComponents<EchoWalker>() )
		{
			if ( Complete() ) break;
			if ( walker.Active && walker.Health>0 ) Mark(painter,walker,walker.WorldPosition,false);
		}
		if ( !snow ) return;
		((Snowspeeder)owner).RadarContact( selected, pilot );
		ReadOnlySpan<int> xOff=[13,23,23,23,13,3,1,3], yOff=[1,4,14,23,23,23,14,4];
		for ( int i=0;i<8;i++ )
			if ( (sectors&(1<<i))!=0 ) Sprite(painter,32+i,rx+xOff[i],ry+yOff[i],Tint(0,0,128,128));
	}
	static readonly string[] Harpoons=["No harpoons left!","Harpoons left:  1","Harpoons left:  2","Harpoons left:  3"];
	static readonly string[] Counts=["","Missiles: 1","Missiles: 2","Missiles: 3","Missiles: 4","Missiles: 5"];
}

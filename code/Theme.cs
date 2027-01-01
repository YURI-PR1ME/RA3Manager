using System;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;

namespace CoronaPack {
    // Appearance preferences. Stored per machine in Config/Ui.v1.json and never
    // written into exported profiles. Missing or invalid values fall back to
    // defaults so a damaged file cannot stop the manager from starting.
    internal sealed class UiSettings {
        internal const string FileName="Ui.v1.json";
        internal const double DefaultSplit=400.0/932.0;
        internal const double MinSplit=0.30,MaxSplit=0.55;

        internal string Theme="dark";        // dark | light | transparent
        internal string Accent="gold";       // gold | blue | green | rose | #RRGGBB
        internal int Font=100;               // 85 .. 140 percent
        internal int Density=100;            // 90 .. 115 percent, spacing only
        internal int Opacity=100;            // 60 .. 100 percent window opacity
        internal double Split=DefaultSplit;  // list share of the list/detail row
        internal Rectangle Window=Rectangle.Empty;
        internal bool Maximized;

        internal UiSettings Clone() {
            return new UiSettings{Theme=Theme,Accent=Accent,Font=Font,Density=Density,Opacity=Opacity,
                Split=Split,Window=Window,Maximized=Maximized};
        }
        internal static bool ValidAccent(string value) {
            if(value=="gold"||value=="blue"||value=="green"||value=="rose") return true;
            return Regex.IsMatch(value,@"\A#[0-9A-Fa-f]{6}\z");
        }
        static int Range(int value,int min,int max) {
            return value<min?min:value>max?max:value;
        }
        internal static UiSettings Load(string file) {
            var result=new UiSettings();
            try {
                if(!File.Exists(file)) return result;
                Map doc=Json.Read(file);
                if(doc.Number("schemaVersion")!=1) return result;
                string theme=doc.Text("theme","dark");
                if(theme=="dark"||theme=="light"||theme=="transparent") result.Theme=theme;
                string accent=doc.Text("accent","gold");
                if(ValidAccent(accent)) result.Accent=accent;
                result.Font=Range(doc.Number("font",100),85,140);
                result.Density=Range(doc.Number("density",100),90,115);
                result.Opacity=Range(doc.Number("opacity",100),60,100);
                result.Split=Math.Max(MinSplit,Math.Min(MaxSplit,
                    doc.Number("split",(int)Math.Round(DefaultSplit*100))/100.0));
                Map window=doc.Child("window");
                int width=window.Number("width",0),height=window.Number("height",0);
                if(width>0&&height>0)
                    result.Window=new Rectangle(window.Number("x",0),window.Number("y",0),width,height);
                result.Maximized=window.Flag("maximized");
            } catch(Exception e) {
                Engine.Log("外观设置无法读取 "+file+" · "+e.Message);
                return new UiSettings();
            }
            return result;
        }
        internal void Save(string file) {
            Json.Save(file,new Map{
                {"schemaVersion",1},{"theme",Theme},{"accent",Accent},{"font",Font},{"density",Density},
                {"opacity",Opacity},{"split",(int)Math.Round(Split*100)},
                {"window",new Map{{"x",Window.X},{"y",Window.Y},{"width",Window.Width},{"height",Window.Height},
                    {"maximized",Maximized}}}
            });
        }
    }

    // The colors of the manager and its custom drawn controls. A new instance is
    // built whenever the appearance settings change; Palette.Current is the
    // palette used by controls that paint themselves.
    internal sealed class Palette {
        internal Color Bg,Card,Raised,Ink,Muted,Accent,Pale,Edge,Error,Good,Selected,
            BannerFrom,BannerTo,BannerInk,BannerRing,Primary,PrimaryBorder,PrimaryHover,SecondaryHover,
            OnPrimary,Field,FieldDisabled,FieldBorder,Knob,Tick,ToggleOn,Track;
        internal static Palette Current=Dark();

        internal static Palette Dark() {
            return new Palette{
                Bg=Color.FromArgb(26,27,31),Card=Color.FromArgb(38,40,46),Raised=Color.FromArgb(49,51,58),
                Ink=Color.FromArgb(244,240,232),Muted=Color.FromArgb(179,177,172),Accent=Color.FromArgb(230,188,114),
                Pale=Color.FromArgb(58,47,40),Edge=Color.FromArgb(79,79,83),Error=Color.FromArgb(255,130,115),
                Good=Color.FromArgb(141,213,172),Selected=Color.FromArgb(69,47,47),
                BannerFrom=Color.FromArgb(141,29,37),BannerTo=Color.FromArgb(40,28,35),
                BannerInk=Color.FromArgb(230,188,114),BannerRing=Color.FromArgb(222,184,135),
                Primary=Color.FromArgb(164,38,46),PrimaryBorder=Color.FromArgb(217,86,77),
                PrimaryHover=Color.FromArgb(190,47,53),SecondaryHover=Color.FromArgb(75,61,59),
                OnPrimary=Color.FromArgb(250,246,238),
                Field=Color.FromArgb(21,22,25),FieldDisabled=Color.FromArgb(41,42,46),
                FieldBorder=Color.FromArgb(88,87,89),Knob=Color.FromArgb(255,255,255),Tick=Color.Maroon,
                ToggleOn=Color.FromArgb(185,43,44),Track=Color.FromArgb(79,79,83)
            };
        }
        internal static Palette Light() {
            return new Palette{
                Bg=Color.FromArgb(243,241,235),Card=Color.FromArgb(255,255,255),Raised=Color.FromArgb(232,229,222),
                Ink=Color.FromArgb(32,34,38),Muted=Color.FromArgb(91,94,101),Accent=Color.FromArgb(150,102,26),
                Pale=Color.FromArgb(238,229,215),Edge=Color.FromArgb(200,196,187),Error=Color.FromArgb(177,45,37),
                Good=Color.FromArgb(31,112,80),Selected=Color.FromArgb(250,227,226),
                BannerFrom=Color.FromArgb(141,29,37),BannerTo=Color.FromArgb(40,28,35),
                BannerInk=Color.FromArgb(230,188,114),BannerRing=Color.FromArgb(222,184,135),
                Primary=Color.FromArgb(164,38,46),PrimaryBorder=Color.FromArgb(217,86,77),
                PrimaryHover=Color.FromArgb(145,31,37),SecondaryHover=Color.FromArgb(212,208,198),
                OnPrimary=Color.FromArgb(250,246,238),
                Field=Color.FromArgb(252,251,248),FieldDisabled=Color.FromArgb(238,236,231),
                FieldBorder=Color.FromArgb(150,146,138),Knob=Color.FromArgb(255,255,255),Tick=Color.Maroon,
                ToggleOn=Color.FromArgb(185,43,44),Track=Color.FromArgb(170,165,156)
            };
        }
        internal static Palette Resolve(UiSettings settings) {
            bool light=settings.Theme=="light";
            Palette result=light?Light():Dark();
            result.Accent=AccentColor(settings.Accent,light);
            return result;
        }
        internal static Color AccentColor(string value,bool light) {
            if(value=="blue") return light?Color.FromArgb(31,94,168):Color.FromArgb(116,170,232);
            if(value=="green") return light?Color.FromArgb(30,112,79):Color.FromArgb(141,213,172);
            if(value=="rose") return light?Color.FromArgb(163,55,89):Color.FromArgb(240,150,170);
            if(value=="gold") return light?Color.FromArgb(150,102,26):Color.FromArgb(230,188,114);
            if(!String.IsNullOrEmpty(value)&&value.Length==7&&value[0]=='#') {
                try { return Readable(ColorTranslator.FromHtml(value),light); }
                catch(Exception) {}
            }
            return light?Color.FromArgb(150,102,26):Color.FromArgb(230,188,114);
        }
        // Keep a user supplied color legible on the chosen surface.
        static Color Readable(Color c,bool light) {
            double l=(0.299*c.R+0.587*c.G+0.114*c.B)/255.0;
            if(light) {
                if(l<=0.55) return c;
                double f=0.55/l;
                return Color.FromArgb((int)Math.Round(c.R*f),(int)Math.Round(c.G*f),(int)Math.Round(c.B*f));
            }
            if(l>=0.45) return c;
            double t=(0.45-l)/(1.0-l);
            return Color.FromArgb((int)Math.Round(c.R+(255-c.R)*t),(int)Math.Round(c.G+(255-c.G)*t),
                (int)Math.Round(c.B+(255-c.B)*t));
        }
    }
}

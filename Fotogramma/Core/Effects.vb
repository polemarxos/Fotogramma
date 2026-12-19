Option Strict On
Imports System.Globalization

Namespace Core

    Public Enum EffectCategory
        Transition
        Color
        Look
        Censor
        Motion
        Style
        Time
    End Enum

    ''' <summary>Περιγραφή ενός εφέ της λίστας FX.</summary>
    Public Class EffectDef
        Public Property Id As String = ""
        Public Property Category As EffectCategory
        Public Property HasDirection As Boolean
        Public Property HasRegion As Boolean
        Public Property HasLut As Boolean
        ''' <summary>Η «ένταση» είναι η αδιαφάνεια του εφέ πάνω στην εικόνα.</summary>
        Public Property AmountIsOpacity As Boolean
        Public Property UsesAmount As Boolean = True
        Public Property DefaultAmount As Double = 0.6
        Public Property DefaultDuration As Double = 3

        Public ReadOnly Property IsTransition As Boolean
            Get
                Return Category = EffectCategory.Transition
            End Get
        End Property
    End Class

    ''' <summary>Ο κατάλογος των εφέ και τα φίλτρα ffmpeg για το καθένα.</summary>
    Public Module Effects

        Public ReadOnly All As List(Of EffectDef) = MakeList()

        Private Function MakeList() As List(Of EffectDef)
            Dim l As New List(Of EffectDef)
            Dim tr = Sub(id As String, dir As Boolean)
                         l.Add(New EffectDef With {.Id = id, .Category = EffectCategory.Transition, .HasDirection = dir, .UsesAmount = False, .DefaultDuration = 1})
                     End Sub
            tr("crossfade", False) : tr("dipblack", False) : tr("dipwhite", False) : tr("wipe", True) : tr("slide", True) : tr("circle", False) : tr("zoom", False) : tr("blur", False)
            Dim fx = Sub(id As String, cat As EffectCategory, opacity As Boolean, def As Double)
                         l.Add(New EffectDef With {.Id = id, .Category = cat, .AmountIsOpacity = opacity, .DefaultAmount = def})
                     End Sub
            fx("brightness", EffectCategory.Color, False, 0.65)
            fx("contrast", EffectCategory.Color, False, 0.65)
            fx("saturation", EffectCategory.Color, False, 0.75)
            fx("temperature", EffectCategory.Color, False, 0.7)
            fx("bw", EffectCategory.Color, True, 1)
            fx("sepia", EffectCategory.Color, True, 1)
            fx("vintage", EffectCategory.Color, True, 1)
            l.Add(New EffectDef With {.Id = "lut", .Category = EffectCategory.Color, .AmountIsOpacity = True, .DefaultAmount = 1, .HasLut = True})
            fx("vignette", EffectCategory.Look, True, 0.8)
            fx("grain", EffectCategory.Look, False, 0.4)
            fx("sharpen", EffectCategory.Look, False, 0.5)
            fx("blurfx", EffectCategory.Look, False, 0.4)
            fx("glow", EffectCategory.Look, True, 0.6)
            l.Add(New EffectDef With {.Id = "blurbox", .Category = EffectCategory.Censor, .HasRegion = True, .DefaultAmount = 0.6})
            l.Add(New EffectDef With {.Id = "pixelate", .Category = EffectCategory.Censor, .HasRegion = True, .DefaultAmount = 0.5})
            fx("kenburns", EffectCategory.Motion, False, 0.5)
            fx("zoomfx", EffectCategory.Motion, False, 0.5)
            fx("shake", EffectCategory.Motion, False, 0.4)
            fx("glitch", EffectCategory.Style, False, 0.5)
            fx("rgbsplit", EffectCategory.Style, False, 0.4)
            fx("mirror", EffectCategory.Style, True, 1)
            fx("oldfilm", EffectCategory.Style, True, 1)
            fx("cinebars", EffectCategory.Style, False, 0.5)
            l.Add(New EffectDef With {.Id = "freeze", .Category = EffectCategory.Time, .UsesAmount = False, .DefaultDuration = 2})
            l.Add(New EffectDef With {.Id = "reverse", .Category = EffectCategory.Time, .UsesAmount = False, .DefaultDuration = 2})
            Return l
        End Function

        ''' <summary>Μέγιστη διάρκεια για το «ανάποδα» (κρατά όλα τα καρέ στη μνήμη).</summary>
        Public Const MaxReverseSeconds As Double = 10

        Public Function Find(id As String) As EffectDef
            Return All.FirstOrDefault(Function(e) e.Id = id)
        End Function

        Public Function DisplayName(id As String) As String
            Dim key = "fx." & id
            Return If(Loc.Has(key), Loc.L(key), id)
        End Function

        Public Function CategoryName(c As EffectCategory) As String
            Return Loc.L(String.Concat("fxcat.", c.ToString()))
        End Function

        Public Function IsTransition(c As TimelineClip) As Boolean
            Dim d = Find(c.Effect)
            Return c.Kind = TrackKind.Effect AndAlso d IsNot Nothing AndAlso d.IsTransition
        End Function

        ''' <summary>Όνομα μετάβασης του φίλτρου xfade.</summary>
        Public Function XfadeName(c As TimelineClip) As String
            Dim dir = If(c.Direction, "left").ToLowerInvariant()
            If dir <> "left" AndAlso dir <> "right" AndAlso dir <> "up" AndAlso dir <> "down" Then dir = "left"
            Select Case c.Effect
                Case "dipblack" : Return "fadeblack"
                Case "dipwhite" : Return "fadewhite"
                Case "wipe" : Return "wipe" & dir
                Case "slide" : Return "slide" & dir
                Case "circle" : Return "circleopen"
                Case "zoom" : Return "zoomin"
                Case "blur" : Return "hblur"
                Case Else : Return "fade"
            End Select
        End Function

        Private Function F(v As Double) As String
            Return v.ToString("0.####", CultureInfo.InvariantCulture)
        End Function

        Private Function Even(v As Double) As Integer
            Return Math.Max(2, CInt(Math.Round(v / 2)) * 2)
        End Function

        ''' <summary>Η περιοχή ενός εφέ σε pixels του καμβά (ζυγές τιμές, μέσα στον καμβά).</summary>
        Public Function RegionPixels(c As TimelineClip, w As Integer, h As Integer) As Rectangle4
            Dim r = c.Region
            Dim rw = Math.Min(w, Even(Math.Max(0.02, r.Width) * w)), rh = Math.Min(h, Even(Math.Max(0.02, r.Height) * h))
            Dim rx = Math.Max(0, Math.Min(w - rw, Even(r.X * w) - 0)), ry = Math.Max(0, Math.Min(h - rh, Even(r.Y * h)))
            rx -= rx Mod 2 : ry -= ry Mod 2
            Return New Rectangle4(rx, ry, Math.Max(2, rw), Math.Max(2, rh))
        End Function

        ''' <summary>
        ''' Φίλτρα του εφέ (από inLbl σε outLbl). s/d: αρχή και διάρκεια (δευτ., στον χρόνο της απόδοσης).
        ''' w/h: διαστάσεις της εικόνας που δέχεται (όλος ο καμβάς ή η περιοχή). k: κλίμακα σε σχέση με τα 1080p.
        ''' </summary>
        Public Function Build(c As TimelineClip, inLbl As String, outLbl As String, uid As String, w As Integer, h As Integer,
                              fps As Double, s As Double, d As Double, k As Double, lutPath As String) As List(Of String)
            Dim a = Math.Max(0, Math.Min(1, c.Amount))
            Dim list As New List(Of String)
            Dim lin = Sub(chain As String) list.Add(inLbl & chain & outLbl)
            Select Case c.Effect
                Case "brightness" : lin("eq=brightness=" & F((a - 0.5) * 0.8))
                Case "contrast" : lin("eq=contrast=" & F(0.2 + a * 1.6))
                Case "saturation" : lin("eq=saturation=" & F(a * 2))
                Case "temperature" : lin("colortemperature=temperature=" & CInt(10000 - a * 7000).ToString(CultureInfo.InvariantCulture))
                Case "bw" : lin("hue=s=0")
                Case "sepia" : lin("colorchannelmixer=.393:.769:.189:0:.349:.686:.168:0:.272:.534:.131")
                Case "vintage" : lin("curves=preset=vintage")
                Case "lut"
                    If lutPath <> "" AndAlso IO.File.Exists(lutPath) Then lin("lut3d=file=" & TimelineRenderer.FilterPath(lutPath)) Else lin("null")
                Case "vignette" : lin("vignette=angle=PI/4")
                Case "grain" : lin("noise=c0s=" & CInt(5 + a * 45).ToString(CultureInfo.InvariantCulture) & ":c0f=t+u")   ' μονόχρωμος κόκκος, όπως στο φιλμ
                Case "sharpen" : lin("unsharp=5:5:" & F(0.5 + a * 2.5))
                Case "blurfx" : lin("gblur=sigma=" & F((1 + a * 29) * k))
                Case "glow"
                    list.Add(inLbl & "split[ga" & uid & "][gb" & uid & "]")
                    list.Add("[gb" & uid & "]gblur=sigma=" & F(18 * k) & "[gc" & uid & "]")
                    list.Add("[ga" & uid & "][gc" & uid & "]blend=c0_mode=screen:c1_mode=normal:c2_mode=normal" & outLbl)   ' μόνο η φωτεινότητα (screen στα χρώματα έβγαζε μωβ)
                Case "blurbox" : lin("gblur=sigma=" & F((4 + a * 40) * k))
                Case "pixelate"
                    Dim n = 4 + a * 36
                    lin("scale=" & Math.Max(1, CInt(w / n)).ToString(CultureInfo.InvariantCulture) & ":" & Math.Max(1, CInt(h / n)).ToString(CultureInfo.InvariantCulture) &
                        ",scale=" & w.ToString(CultureInfo.InvariantCulture) & ":" & h.ToString(CultureInfo.InvariantCulture) & ":flags=neighbor")
                Case "kenburns", "zoomfx"
                    Dim frames = Math.Max(1, d * fps)
                    Dim pz = "min(1,on/" & F(frames) & ")"
                    Dim z = "1+" & F(0.1 + a * 0.4) & "*" & pz
                    Dim x = If(c.Effect = "kenburns", "(iw-iw/zoom)*" & pz, "iw/2-iw/zoom/2")
                    lin("zoompan=z='" & z & "':x='" & x & "':y='ih/2-ih/zoom/2':d=1:s=" & w.ToString(CultureInfo.InvariantCulture) & "x" & h.ToString(CultureInfo.InvariantCulture) &
                        ":fps=" & F(fps) & ",setpts=PTS-STARTPTS+" & F(s) & "/TB")
                Case "shake"
                    Dim m = 0.01 + a * 0.05
                    Dim sw = Even(w * (1 + 2 * m)), sh = Even(h * (1 + 2 * m))
                    lin("scale=" & sw.ToString(CultureInfo.InvariantCulture) & ":" & sh.ToString(CultureInfo.InvariantCulture) &
                        ",crop=" & w.ToString(CultureInfo.InvariantCulture) & ":" & h.ToString(CultureInfo.InvariantCulture) &
                        ":x='(iw-ow)/2*(1+0.9*sin(t*29)*cos(t*11))':y='(ih-oh)/2*(1+0.9*sin(t*23+1)*cos(t*7))'")
                Case "glitch"
                    Dim px = CInt(Math.Max(2, (4 + a * 24) * k))
                    lin("rgbashift=rh=-" & px.ToString(CultureInfo.InvariantCulture) & ":bh=" & px.ToString(CultureInfo.InvariantCulture) &
                        ":gv=" & (px \ 2).ToString(CultureInfo.InvariantCulture) & ",noise=alls=" & CInt(10 + a * 30).ToString(CultureInfo.InvariantCulture) & ":allf=t")
                Case "rgbsplit"
                    Dim px = CInt(Math.Max(2, (3 + a * 30) * k))
                    lin("rgbashift=rh=-" & px.ToString(CultureInfo.InvariantCulture) & ":bh=" & px.ToString(CultureInfo.InvariantCulture))
                Case "mirror"
                    list.Add(inLbl & "split[ma" & uid & "][mb" & uid & "]")
                    list.Add("[mb" & uid & "]crop=" & (w \ 2).ToString(CultureInfo.InvariantCulture) & ":ih:0:0,hflip[mc" & uid & "]")
                    list.Add("[ma" & uid & "][mc" & uid & "]overlay=x=" & (w - w \ 2).ToString(CultureInfo.InvariantCulture) & ":y=0" & outLbl)
                Case "oldfilm" : lin("curves=preset=vintage,noise=alls=18:allf=t,vignette=angle=PI/4,eq=brightness='0.04*sin(t*40)':eval=frame")
                Case "cinebars"
                    Dim bh = Even(h * (0.04 + a * 0.14) / 1)
                    lin("drawbox=x=0:y=0:w=iw:h=" & bh.ToString(CultureInfo.InvariantCulture) & ":color=black:t=fill,drawbox=x=0:y=ih-" & bh.ToString(CultureInfo.InvariantCulture) &
                        ":w=iw:h=" & bh.ToString(CultureInfo.InvariantCulture) & ":color=black:t=fill")
                Case Else : lin("null")
            End Select
            Return list
        End Function

    End Module

    ''' <summary>Ορθογώνιο σε pixels (χωρίς System.Drawing, για να τρέχει και στα tests).</summary>
    Public Structure Rectangle4
        Public X, Y, Width, Height As Integer
        Public Sub New(x As Integer, y As Integer, w As Integer, h As Integer)
            Me.X = x : Me.Y = y : Me.Width = w : Me.Height = h
        End Sub
    End Structure

End Namespace

Option Strict On
Imports System.Globalization

Namespace Core

    ''' <summary>Κείμενα της εφαρμογής σε Ελληνικά και Αγγλικά.</summary>
    Public Module Loc

        Public Property Language As String = "el"

        Public Function L(key As String, ParamArray args As Object()) As String
            Dim pair As (El As String, En As String) = Nothing
            Dim text As String
            If Texts.TryGetValue(key, pair) Then
                text = If(Language = "en", pair.En, pair.El)
            Else
                text = key
            End If
            If args IsNot Nothing AndAlso args.Length > 0 Then
                Try
                    Return String.Format(CultureInfo.CurrentCulture, text, args)
                Catch ex As FormatException
                    Return text
                End Try
            End If
            Return text
        End Function

        Public Function Has(key As String) As Boolean
            Return Texts.ContainsKey(key)
        End Function

        ''' <summary>Προειδοποιήσεις εισαγωγής ("warn.hb.encoder:nvenc_xx" → κείμενο με την τιμή).</summary>
        Public Function Warning(w As String) As String
            Dim i = w.IndexOf(":"c)
            If i > 0 Then Return L(w.Substring(0, i), w.Substring(i + 1))
            Return L(w)
        End Function

        Public ReadOnly Property AllKeys As IEnumerable(Of String)
            Get
                Return Texts.Keys
            End Get
        End Property

        Public Function Pair(key As String) As (El As String, En As String)
            Return Texts(key)
        End Function

        Private ReadOnly Texts As New Dictionary(Of String, (El As String, En As String)) From {
            {"common.save", ("Αποθήκευση", "Save")},
            {"common.cancel", ("Ακύρωση", "Cancel")},
            {"tab.editor", ("Επεξεργασία", "Editor")},
            {"tab.batch", ("Μαζική μετατροπή", "Batch convert")},
            {"menu.file", ("Αρχείο", "File")},
            {"menu.open.editor", ("Άνοιγμα στην Επεξεργασία…", "Open in Editor…")},
            {"menu.open.batch", ("Προσθήκη στη Μαζική μετατροπή…", "Add to Batch convert…")},
            {"menu.exit", ("Έξοδος", "Exit")},
            {"menu.tools", ("Εργαλεία", "Tools")},
            {"menu.ffmpeg.update", ("Λήψη / ενημέρωση ffmpeg…", "Download / update ffmpeg…")},
            {"menu.gpu.redetect", ("Νέος έλεγχος κάρτας γραφικών", "Detect graphics card again")},
            {"menu.datafolder", ("Άνοιγμα φακέλου δεδομένων", "Open data folder")},
            {"menu.settings", ("Ρυθμίσεις…", "Settings…")},
            {"menu.help", ("Βοήθεια", "Help")},
            {"menu.shortcuts", ("Συντομεύσεις πληκτρολογίου", "Keyboard shortcuts")},
            {"menu.checkupdates", ("Έλεγχος για ενημερώσεις", "Check for updates")},
            {"menu.github", ("Σελίδα στο GitHub", "GitHub page")},
            {"menu.about", ("Σχετικά", "About")},
            {"help.shortcuts", ("Στην Επεξεργασία:" & vbCrLf & vbCrLf &
                                "Space – Αναπαραγωγή / παύση" & vbCrLf &
                                "I – Ορισμός αρχής" & vbCrLf &
                                "O – Ορισμός τέλους" & vbCrLf &
                                "← / → – 1 δευτερόλεπτο πίσω / μπροστά" & vbCrLf &
                                "Shift + ← / → – 10 δευτερόλεπτα" & vbCrLf &
                                ". – Επόμενο καρέ" & vbCrLf & vbCrLf &
                                "Στη Μαζική μετατροπή:" & vbCrLf & vbCrLf &
                                "Delete – Αφαίρεση επιλεγμένων" & vbCrLf &
                                "Διπλό κλικ – Λεπτομέρειες αρχείου",
                                "In the Editor:" & vbCrLf & vbCrLf &
                                "Space – Play / pause" & vbCrLf &
                                "I – Set start" & vbCrLf &
                                "O – Set end" & vbCrLf &
                                "← / → – 1 second back / forward" & vbCrLf &
                                "Shift + ← / → – 10 seconds" & vbCrLf &
                                ". – Next frame" & vbCrLf & vbCrLf &
                                "In Batch convert:" & vbCrLf & vbCrLf &
                                "Delete – Remove selected" & vbCrLf &
                                "Double-click – File details")},
            {"about.text", ("Fotogramma {0}" & vbCrLf & "Video editor και batch video converter." & vbCrLf & vbCrLf &
                            "Χρησιμοποιεί το ffmpeg (FFmpeg-Builds του BtbN) για επεξεργασία και το LibVLC (VideoLAN) για προεπισκόπηση." & vbCrLf & vbCrLf & "{1}",
                            "Fotogramma {0}" & vbCrLf & "Video editor and batch video converter." & vbCrLf & vbCrLf &
                            "Uses ffmpeg (BtbN FFmpeg-Builds) for processing and LibVLC (VideoLAN) for preview." & vbCrLf & vbCrLf & "{1}")},
            {"gpu.detecting", ("Έλεγχος κάρτας γραφικών…", "Detecting graphics card…")},
            {"gpu.label", ("Επιτάχυνση: {0}", "Acceleration: {0}")},
            {"gpu.none", ("μόνο CPU", "CPU only")},
            {"hw.auto", ("Αυτόματα (κάρτα γραφικών αν υπάρχει)", "Automatic (graphics card if available)")},
            {"hw.cpu", ("CPU (πιο αργό, καλύτερη ποιότητα)", "CPU (slower, best quality)")},
            {"ffmpeg.notfound", ("Δεν βρέθηκε το ffmpeg", "ffmpeg not found")},
            {"ffmpeg.missing.q", ("Το Fotogramma χρειάζεται το ffmpeg για να δουλέψει και δεν βρέθηκε στον υπολογιστή." & vbCrLf & vbCrLf &
                                  "Να το κατεβάσω τώρα (περίπου 100–200 MB, από τα FFmpeg-Builds στο GitHub);",
                                  "Fotogramma needs ffmpeg and it was not found on this computer." & vbCrLf & vbCrLf &
                                  "Download it now (about 100–200 MB, from FFmpeg-Builds on GitHub)?")},
            {"ffmpeg.busy", ("Περίμενε να τελειώσουν οι μετατροπές πριν ενημερώσεις το ffmpeg.", "Wait for the conversions to finish before updating ffmpeg.")},
            {"ffmpeg.custom.q", ("Χρησιμοποιείται δικό σου ffmpeg:" & vbCrLf & "{0}" & vbCrLf & vbCrLf & "Να κατεβάσω το ffmpeg της εφαρμογής και να χρησιμοποιείται αυτό;",
                                 "Your own ffmpeg is in use:" & vbCrLf & "{0}" & vbCrLf & vbCrLf & "Download the app's own ffmpeg and use that instead?")},
            {"ffmpeg.checkfail", ("Δεν ήταν δυνατός ο έλεγχος για νέο ffmpeg.", "Could not check for a new ffmpeg.")},
            {"ffmpeg.uptodate.q", ("Έχεις ήδη την τελευταία έκδοση του ffmpeg ({0})." & vbCrLf & vbCrLf & "Να την κατεβάσω ξανά (με τις τελευταίες διορθώσεις);",
                                   "You already have the latest ffmpeg ({0})." & vbCrLf & vbCrLf & "Download it again (with the latest fixes)?")},
            {"ffmpeg.toolsreadonly", ("Δεν επιτρέπεται εγγραφή στον φάκελο εργαλείων:" & vbCrLf & "{0}" & vbCrLf & vbCrLf & "Εγκατάστησε την εφαρμογή με το Fotogramma-Setup ή βάλε τη φορητή έκδοση σε φάκελο με δικαίωμα εγγραφής.",
                                       "Can't write to the tools folder:" & vbCrLf & "{0}" & vbCrLf & vbCrLf & "Install the app with Fotogramma-Setup, or put the portable version in a folder you can write to.")},
            {"ffmpeg.download.msg2", ("Λήψη ffmpeg {0}…", "Downloading ffmpeg {0}…")},
            {"net.ratelimit", ("Το GitHub περιόρισε προσωρινά τις συνδέσεις από το δίκτυό σου. Δοκίμασε ξανά σε λίγο.", "GitHub is temporarily limiting requests from your network. Try again in a while.")},
            {"ffmpeg.updating", ("Ενημέρωση ffmpeg…", "Updating ffmpeg…")},
            {"ffmpeg.download.title", ("Λήψη ffmpeg", "Downloading ffmpeg")},
            {"ffmpeg.download.msg", ("Λήψη ffmpeg {0} (περίπου {1} MB)…", "Downloading ffmpeg {0} (about {1} MB)…")},
            {"ffmpeg.downloadfail", ("Η λήψη του ffmpeg απέτυχε.", "The ffmpeg download failed.")},
            {"ffmpeg.installed", ("Εγκαταστάθηκε το ffmpeg {0}.", "ffmpeg {0} was installed.")},
            {"update.available", ("Νέα έκδοση {0} – κλικ για ενημέρωση", "New version {0} – click to update")},
            {"update.none", ("Έχεις την τελευταία έκδοση ({0}).", "You have the latest version ({0}).")},
            {"update.fail", ("Η ενημέρωση απέτυχε.", "The update failed.")},
            {"update.busy", ("Περίμενε να τελειώσουν οι εργασίες πριν την ενημέρωση.", "Wait for running jobs to finish before updating.")},
            {"update.q", ("Υπάρχει νέα έκδοση {0} (έχεις την {1}). Να γίνει ενημέρωση τώρα; Η εφαρμογή θα κλείσει και θα ξανανοίξει.",
                          "Version {0} is available (you have {1}). Update now? The app will close and reopen.")},
            {"update.title", ("Ενημέρωση Fotogramma", "Updating Fotogramma")},
            {"update.downloading", ("Λήψη έκδοσης {0}…", "Downloading version {0}…")},
            {"set.title", ("Ρυθμίσεις", "Settings")},
            {"set.language", ("Γλώσσα", "Language")},
            {"set.theme", ("Θέμα", "Theme")},
            {"set.theme.dark", ("Σκούρο", "Dark")},
            {"set.theme.light", ("Ανοιχτό", "Light")},
            {"set.ffmpeg", ("Φάκελος ffmpeg", "ffmpeg folder")},
            {"set.ffmpeg.placeholder", ("κενό = αυτόματα", "empty = automatic")},
            {"set.ffmpeg.invalid", ("Ο φάκελος πρέπει να περιέχει ffmpeg.exe και ffprobe.exe.", "The folder must contain ffmpeg.exe and ffprobe.exe.")},
            {"set.outdir", ("Φάκελος εξόδου", "Output folder")},
            {"set.suffix", ("Κατάληξη ονόματος", "File name suffix")},
            {"set.suffix.invalid", ("Η κατάληξη περιέχει χαρακτήρες που δεν επιτρέπονται σε όνομα αρχείου.", "The suffix contains characters not allowed in file names.")},
            {"set.checkupdates", ("Έλεγχος για νέα έκδοση στην εκκίνηση", "Check for a new version at startup")},
            {"set.ffupdates", ("Αυτόματη ενημέρωση του ffmpeg της εφαρμογής", "Update the app's ffmpeg automatically")},
            {"set.notify", ("Ειδοποίηση όταν τελειώνει μια εργασία", "Notify me when a job finishes")},
            {"set.restart.q", ("Η αλλαγή γλώσσας ή θέματος θέλει επανεκκίνηση. Επανεκκίνηση τώρα;", "Changing language or theme needs a restart. Restart now?")},
            {"set.restart.later", ("Η αλλαγή θα εφαρμοστεί στο επόμενο άνοιγμα της εφαρμογής.", "The change will apply the next time the app starts.")},
            {"exit.busy.q", ("Υπάρχουν εργασίες σε εξέλιξη. Να ακυρωθούν και να κλείσει η εφαρμογή;", "Jobs are still running. Cancel them and close the app?")},
            {"filter.media", ("Βίντεο και ήχος|*.mp4;*.mkv;*.mov;*.avi;*.wmv;*.webm;*.m4v;*.mpg;*.mpeg;*.ts;*.m2ts;*.mts;*.flv;*.3gp;*.vob;*.ogv;*.mxf;*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.opus;*.wma;*.ac3|Όλα τα αρχεία|*.*",
                              "Video and audio|*.mp4;*.mkv;*.mov;*.avi;*.wmv;*.webm;*.m4v;*.mpg;*.mpeg;*.ts;*.m2ts;*.mts;*.flv;*.3gp;*.vob;*.ogv;*.mxf;*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.opus;*.wma;*.ac3|All files|*.*")},
            {"filter.audio", ("Ήχος|*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.opus;*.wma;*.ac3|Όλα τα αρχεία|*.*", "Audio|*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg;*.opus;*.wma;*.ac3|All files|*.*")},
            {"filter.subs", ("Υπότιτλοι|*.srt;*.ass;*.ssa;*.vtt|Όλα τα αρχεία|*.*", "Subtitles|*.srt;*.ass;*.ssa;*.vtt|All files|*.*")},
            {"filter.hbjson", ("Presets HandBrake (*.json)|*.json|Όλα τα αρχεία|*.*", "HandBrake presets (*.json)|*.json|All files|*.*")},
            {"batch.col.file", ("Αρχείο", "File")},
            {"batch.col.duration", ("Διάρκεια", "Duration")},
            {"batch.col.video", ("Πηγή", "Source")},
            {"batch.col.status", ("Κατάσταση", "Status")},
            {"batch.col.progress", ("Πρόοδος", "Progress")},
            {"batch.col.output", ("Έξοδος", "Output")},
            {"batch.addfiles", ("Προσθήκη αρχείων…", "Add files…")},
            {"batch.addfolder", ("Προσθήκη φακέλου…", "Add folder…")},
            {"batch.remove", ("Αφαίρεση", "Remove")},
            {"batch.clear", ("Καθαρισμός λίστας", "Clear list")},
            {"batch.drophint", ("ή σύρε αρχεία και φακέλους στη λίστα", "or drag files and folders onto the list")},
            {"batch.settings", ("Ρυθμίσεις μετατροπής", "Conversion settings")},
            {"batch.preset", ("Preset", "Preset")},
            {"batch.preset.edit", ("Επεξεργασία…", "Edit…")},
            {"batch.preset.new", ("Νέο…", "New…")},
            {"batch.preset.delete", ("Διαγραφή", "Delete")},
            {"batch.preset.import", ("Εισαγωγή preset HandBrake…", "Import HandBrake preset…")},
            {"batch.preset.confirmdelete", ("Διαγραφή του preset «{0}»;", "Delete preset ""{0}""?")},
            {"batch.builtin.copy", ("Τα ενσωματωμένα presets δεν αλλάζουν. Θα δημιουργηθεί αντίγραφο που μπορείς να επεξεργαστείς.",
                                    "Built-in presets can't be changed. A copy you can edit will be created.")},
            {"batch.builtin.nodelete", ("Τα ενσωματωμένα presets δεν διαγράφονται.", "Built-in presets can't be deleted.")},
            {"batch.copysuffix", ("(αντίγραφο)", "(copy)")},
            {"batch.overrides", ("Αλλαγές", "Overrides")},
            {"batch.frompreset", ("Από το preset", "From preset")},
            {"batch.quality", ("Ποιότητα", "Quality")},
            {"batch.qualityshort", ("ποιότητα", "quality")},
            {"batch.encoder", ("Encoder", "Encoder")},
            {"batch.output", ("Φάκελος εξόδου", "Output folder")},
            {"batch.out.placeholder", ("κενό = δίπλα στο αρχικό αρχείο", "empty = next to the original file")},
            {"batch.parallel", ("Ταυτόχρονα", "At once")},
            {"batch.saveaspreset", ("Αποθήκευση ως preset…", "Save as preset…")},
            {"batch.start", ("▶  Έναρξη", "▶  Start")},
            {"batch.pause", ("Παύση", "Pause")},
            {"batch.resume", ("Συνέχεια", "Resume")},
            {"batch.cancel", ("Ακύρωση", "Cancel")},
            {"batch.cancel.confirm", ("Να ακυρωθούν όλες οι μετατροπές που απομένουν;", "Cancel all remaining conversions?")},
            {"batch.summary", ("{0} αρχεία · {1} έτοιμα · {2} με σφάλμα · συνολική διάρκεια {3}", "{0} files · {1} done · {2} failed · total duration {3}")},
            {"batch.finished", ("Η μαζική μετατροπή τελείωσε: {0} έτοιμα, {1} με σφάλμα.", "Batch conversion finished: {0} done, {1} failed.")},
            {"batch.nomedia", ("Δεν βρέθηκαν αρχεία βίντεο ή ήχου.", "No video or audio files found.")},
            {"batch.audioonly", ("Μόνο ήχος", "Audio only")},
            {"batch.fallback.short", ("δεν βρέθηκε η κάρτα, CPU", "card not found, CPU")},
            {"batch.openfolder.q", ("Άνοιγμα του φακέλου;", "Open the folder?")},
            {"job.waiting", ("Σε αναμονή", "Waiting")},
            {"job.analyzing", ("Έλεγχος αρχείου…", "Reading file…")},
            {"job.running", ("Μετατροπή…", "Converting…")},
            {"job.paused", ("Σε παύση", "Paused")},
            {"job.done", ("✓ Έτοιμο", "✓ Done")},
            {"job.done.cpu", ("✓ Έτοιμο (CPU)", "✓ Done (CPU)")},
            {"job.failed", ("✗ Σφάλμα", "✗ Failed")},
            {"job.cancelled", ("Ακυρώθηκε", "Cancelled")},
            {"job.unreadable", ("Το αρχείο δεν διαβάζεται:", "Can't read the file:")},
            {"note.fallback", ("Η κάρτα γραφικών του preset δεν βρέθηκε, οπότε η μετατροπή έγινε με τον επεξεργαστή (CPU).", "The preset's graphics card was not found, so the CPU was used.")},
            {"note.subs.skipped", ("Οι υπότιτλοι του αρχείου είναι εικόνες (π.χ. PGS/DVD) και δεν χωρούν σε αυτόν τον τύπο αρχείου· παραλείφθηκαν. Με MKV κρατιούνται.",
                                   "The file's subtitles are images (e.g. PGS/DVD) and don't fit this file type, so they were skipped. MKV keeps them.")},
            {"note.target.toolong", ("Το βίντεο έχει πολύ μεγάλη διάρκεια για το όριο μεγέθους· το αρχείο θα βγει μεγαλύτερο.", "The video is too long for the size limit; the file will be larger.")},
            {"note.copy.keyframe", ("Γρήγορο κόψιμο: η αρχή μπορεί να μετακινηθεί λίγο, στο κοντινότερο keyframe.", "Fast cut: the start may move slightly, to the nearest keyframe.")},
            {"note.gpufailed", ("Η κάρτα γραφικών δεν δέχτηκε τις ρυθμίσεις (π.χ. 10-bit σε παλιότερη κάρτα), οπότε η μετατροπή έγινε με CPU.", "The graphics card rejected the settings (e.g. 10-bit on an older card), so the CPU was used.")},
            {"note.cropped", ("Αφαιρέθηκαν μαύρες λωρίδες.", "Black bars were removed.")},
            {"note.novideo", ("Το αρχείο δεν έχει βίντεο· κρατήθηκε μόνο ο ήχος.", "The file has no video; only the audio was kept.")},
            {"hb.imported", ("Εισήχθησαν:", "Imported:")},
            {"hb.none", ("Το αρχείο δεν περιέχει presets του HandBrake.", "The file contains no HandBrake presets.")},
            {"hb.error", ("Το αρχείο δεν είναι έγκυρο preset του HandBrake.", "The file is not a valid HandBrake preset.")},
            {"warn.hb.12bit", ("12-bit: θα γίνει 10-bit", "12-bit: will be 10-bit")},
            {"warn.hb.mf", ("Media Foundation encoder: θα χρησιμοποιηθεί η κάρτα γραφικών αυτόματα", "Media Foundation encoder: the graphics card will be picked automatically")},
            {"warn.hb.encoder", ("Άγνωστος encoder «{0}»: θα χρησιμοποιηθεί H.264", "Unknown encoder ""{0}"": H.264 will be used")},
            {"warn.hb.multipass", ("Πολλαπλά περάσματα (multi-pass): θα γίνει ένα πέρασμα", "Multi-pass: a single pass will be used")},
            {"warn.hb.extraopts", ("Επιπλέον επιλογές encoder: αγνοούνται", "Extra encoder options: ignored")},
            {"warn.hb.customcrop", ("Χειροκίνητο crop: δεν μεταφέρεται (χρησιμοποίησε το crop του Editor)", "Custom crop: not imported (use the Editor's crop)")},
            {"warn.hb.pad", ("Padding: δεν μεταφέρεται", "Padding: not imported")},
            {"warn.hb.detelecine", ("Detelecine: δεν μεταφέρεται", "Detelecine: not imported")},
            {"warn.hb.denoise", ("Denoise: χρησιμοποιείται το hqdn3d του ffmpeg (κοντινό, όχι ίδιο)", "Denoise: ffmpeg's hqdn3d is used (close, not identical)")},
            {"warn.hb.sharpen", ("Sharpen: χρησιμοποιείται το unsharp του ffmpeg (κοντινό, όχι ίδιο)", "Sharpen: ffmpeg's unsharp is used (close, not identical)")},
            {"warn.hb.deblock", ("Deblock: δεν μεταφέρεται", "Deblock: not imported")},
            {"warn.hb.chromasmooth", ("Chroma smooth: δεν μεταφέρεται", "Chroma smooth: not imported")},
            {"warn.hb.colorspace", ("Αλλαγή χρωματικού χώρου: δεν μεταφέρεται", "Colorspace change: not imported")},
            {"warn.hb.pfr", ("Peak frame rate: χρησιμοποιείται σταθερό fps", "Peak frame rate: constant fps is used")},
            {"warn.hb.multiaudio", ("Πολλά κομμάτια ήχου με διαφορετικές ρυθμίσεις: εφαρμόζεται το πρώτο σε όλα", "Several audio encoders: the first one is used for all tracks")},
            {"warn.hb.gain", ("Ενίσχυση ήχου (gain): δεν μεταφέρεται", "Audio gain: not imported")},
            {"warn.hb.vorbis", ("Vorbis: θα χρησιμοποιηθεί Opus", "Vorbis: Opus will be used")},
            {"warn.hb.audio", ("Άγνωστος encoder ήχου «{0}»: θα χρησιμοποιηθεί AAC", "Unknown audio encoder ""{0}"": AAC will be used")},
            {"warn.hb.burn", ("Ενσωμάτωση υποτίτλων στην εικόνα: δεν μεταφέρεται (χρησιμοποίησε τον Editor)", "Burned-in subtitles: not imported (use the Editor)")},
            {"pe.title.new", ("Νέο preset", "New preset")},
            {"pe.title.edit", ("Επεξεργασία preset", "Edit preset")},
            {"pe.name", ("Όνομα", "Name")},
            {"pe.container", ("Τύπος αρχείου", "File type")},
            {"pe.video", ("Βίντεο", "Video")},
            {"pe.video.copy", ("Αντιγραφή (χωρίς re-encode)", "Copy (no re-encode)")},
            {"pe.video.none", ("Χωρίς βίντεο (μόνο ήχος)", "No video (audio only)")},
            {"pe.tenbit", ("10-bit", "10-bit")},
            {"pe.hw", ("Encoder", "Encoder")},
            {"pe.mode", ("Μέγεθος / ποιότητα", "Size / quality")},
            {"pe.mode.quality", ("Σταθερή ποιότητα", "Constant quality")},
            {"pe.mode.bitrate", ("Μέσος ρυθμός bit", "Average bitrate")},
            {"pe.mode.size", ("Στόχος μεγέθους", "Target size")},
            {"pe.quality.hint", ("μικρότερο = καλύτερη ποιότητα, μεγαλύτερο αρχείο (συνήθως 18–28)", "lower = better quality, bigger file (usually 18–28)")},
            {"pe.speed", ("Ταχύτητα encoder", "Encoder speed")},
            {"pe.speed.1", ("Πολύ γρήγορο", "Very fast")},
            {"pe.speed.2", ("Γρηγορότερο", "Faster")},
            {"pe.speed.3", ("Γρήγορο", "Fast")},
            {"pe.speed.4", ("Μέτριο (medium)", "Medium")},
            {"pe.speed.5", ("Αργό, καλύτερη συμπίεση", "Slow, better compression")},
            {"pe.speed.6", ("Πιο αργό", "Slower")},
            {"pe.speed.7", ("Πολύ αργό, μέγιστη συμπίεση", "Very slow, best compression")},
            {"pe.res", ("Ανάλυση", "Resolution")},
            {"pe.res.same", ("Ίδια με την πηγή", "Same as source")},
            {"pe.upscale", ("Και μεγέθυνση μικρότερων", "Also upscale smaller ones")},
            {"pe.fps", ("Καρέ/δευτ.", "Frame rate")},
            {"pe.fps.same", ("Ίδια με την πηγή", "Same as source")},
            {"pe.cfr", ("Σταθερός ρυθμός (CFR)", "Constant rate (CFR)")},
            {"pe.deint", ("Deinterlace", "Deinterlace")},
            {"pe.deint.off", ("Όχι", "Off")},
            {"pe.deint.auto", ("Μόνο όπου χρειάζεται (decomb)", "Only where needed (decomb)")},
            {"pe.deint.always", ("Πάντα", "Always")},
            {"pe.filters", ("Φίλτρα", "Filters")},
            {"pe.autocrop", ("Αφαίρεση μαύρων λωρίδων", "Remove black bars")},
            {"pe.denoise", ("Μείωση θορύβου", "Denoise")},
            {"pe.sharpen", ("Όξυνση", "Sharpen")},
            {"pe.gray", ("Ασπρόμαυρο", "Grayscale")},
            {"pe.audio", ("Ήχος", "Audio")},
            {"pe.audio.copy", ("Αντιγραφή ήχου", "Copy audio")},
            {"pe.audio.none", ("Χωρίς ήχο", "No audio")},
            {"pe.channels", ("Κανάλια", "Channels")},
            {"pe.ch.same", ("Ίδια με την πηγή", "Same as source")},
            {"pe.copysame", ("Αντιγραφή αν είναι ήδη ίδιος codec", "Copy if already the same codec")},
            {"pe.audiotracks", ("Κομμάτια ήχου", "Audio tracks")},
            {"pe.subs", ("Υπότιτλοι", "Subtitles")},
            {"pe.tracks.none", ("Κανένα", "None")},
            {"pe.tracks.first", ("Το πρώτο", "First")},
            {"pe.tracks.all", ("Όλα", "All")},
            {"pe.other", ("Άλλα", "Other")},
            {"pe.chapters", ("Κεφάλαια", "Chapters")},
            {"pe.metadata", ("Metadata", "Metadata")},
            {"pe.web", ("Γρήγορη έναρξη στο web", "Web optimized")},
            {"ed.drop", ("Σύρε εδώ ένα ή περισσότερα βίντεο" & vbCrLf & "ή πάτα «Προσθήκη…» δεξιά", "Drag one or more videos here" & vbCrLf & "or press ""Add…"" on the right")},
            {"ed.nopreview", ("Η προεπισκόπηση δεν είναι διαθέσιμη (LibVLC). Η επεξεργασία δουλεύει κανονικά.", "Preview is not available (LibVLC). Editing still works.")},
            {"ed.tip.play", ("Αναπαραγωγή / παύση (Space)", "Play / pause (Space)")},
            {"ed.tip.start", ("Στην αρχή", "To the start")},
            {"ed.tip.back", ("5 δευτερόλεπτα πίσω", "5 seconds back")},
            {"ed.tip.fwd", ("5 δευτερόλεπτα μπροστά", "5 seconds forward")},
            {"ed.tip.frame", ("Επόμενο καρέ (.)", "Next frame (.)")},
            {"ed.setin", ("[ Αρχή", "[ Start")},
            {"ed.setout", ("Τέλος ]", "End ]")},
            {"ed.tip.setin", ("Η τρέχουσα θέση γίνεται αρχή του κλιπ (I)", "Current position becomes the clip start (I)")},
            {"ed.tip.setout", ("Η τρέχουσα θέση γίνεται τέλος του κλιπ (O)", "Current position becomes the clip end (O)")},
            {"ed.resetrange", ("Όλο το βίντεο", "Whole video")},
            {"ed.length", ("Διάρκεια: {0}", "Length: {0}")},
            {"ed.g.clips", ("Κλιπ (ενώνονται με αυτή τη σειρά)", "Clips (joined in this order)")},
            {"ed.clip.add", ("Προσθήκη…", "Add…")},
            {"ed.clip.remove", ("Αφαίρεση", "Remove")},
            {"ed.tip.up", ("Μετακίνηση πάνω", "Move up")},
            {"ed.tip.down", ("Μετακίνηση κάτω", "Move down")},
            {"ed.clip.hint", ("Αρχή/τέλος ορίζονται για το επιλεγμένο κλιπ.", "Start/end apply to the selected clip.")},
            {"ed.g.image", ("Εικόνα", "Picture")},
            {"ed.rotate", ("Περιστροφή", "Rotate")},
            {"ed.rot.0", ("Καμία", "None")},
            {"ed.rot.90", ("90° δεξιά", "90° right")},
            {"ed.rot.180", ("180°", "180°")},
            {"ed.rot.270", ("90° αριστερά", "90° left")},
            {"ed.mirror", ("Καθρέφτης", "Mirror")},
            {"ed.fliph", ("Οριζόντια", "Horizontal")},
            {"ed.flipv", ("Κάθετα", "Vertical")},
            {"ed.crop", ("Crop (pixels)", "Crop (pixels)")},
            {"ed.crop.w", ("Πλάτος", "Width")},
            {"ed.crop.h", ("Ύψος", "Height")},
            {"ed.crop.auto", ("Μαύρες λωρίδες", "Black bars")},
            {"ed.tip.autocrop", ("Βρίσκει αυτόματα τις μαύρες λωρίδες και συμπληρώνει το crop", "Finds black bars and fills in the crop")},
            {"ed.crop.clear", ("Μηδενισμός", "Reset")},
            {"ed.crop.detecting", ("Αναζήτηση μαύρων λωρίδων…", "Looking for black bars…")},
            {"ed.crop.none", ("Δεν βρέθηκαν μαύρες λωρίδες.", "No black bars found.")},
            {"ed.crop.found", ("Crop: {0}", "Crop: {0}")},
            {"ed.preview.hint", ("Η περιστροφή, το crop και η ταχύτητα φαίνονται στο τελικό αρχείο ή στη «Δοκιμή 5″».", "Rotation, crop and speed show in the final file or in the ""5″ test"".")},
            {"ed.g.audio", ("Ήχος", "Audio")},
            {"ed.mute", ("Σίγαση (χωρίς ήχο)", "Mute (no audio)")},
            {"ed.volume", ("Ένταση", "Volume")},
            {"ed.replaceaudio", ("Αντικατάσταση με", "Replace with")},
            {"ed.tip.clear", ("Καθαρισμός", "Clear")},
            {"ed.extractaudio", ("Εξαγωγή ήχου σε MP3…", "Extract audio to MP3…")},
            {"ed.g.subs", ("Υπότιτλοι", "Subtitles")},
            {"ed.subs.file", ("Αρχείο (.srt/.ass)", "File (.srt/.ass)")},
            {"ed.subs.burn", ("Μέσα στην εικόνα (burn-in)", "Burned into the picture")},
            {"ed.subs.soft", ("Ως ξεχωριστό track", "As a separate track")},
            {"ed.g.speed", ("Ταχύτητα", "Speed")},
            {"ed.speed", ("Ταχύτητα", "Speed")},
            {"ed.g.tools", ("Εργαλεία", "Tools")},
            {"ed.frame", ("Αποθήκευση καρέ ως εικόνα (PNG)…", "Save frame as image (PNG)…")},
            {"ed.tip.frame.save", ("Αποθηκεύει το καρέ της τρέχουσας θέσης", "Saves the frame at the current position")},
            {"ed.gif.width", ("Πλάτος", "Width")},
            {"ed.gif", ("Δημιουργία GIF (αρχή → τέλος)…", "Make GIF (start → end)…")},
            {"ed.gif.long", ("Το κλιπ διαρκεί {0}. Ένα τόσο μεγάλο GIF θα είναι πολύ βαρύ. Να συνεχίσω;", "The clip is {0} long. Such a long GIF will be very large. Continue?")},
            {"ed.testpreview", ("Δοκιμή 5″ με όλες τις αλλαγές", "5″ test with all changes")},
            {"ed.tip.testpreview", ("Φτιάχνει 5 δευτερόλεπτα από την τρέχουσα θέση και τα ανοίγει στον player", "Renders 5 seconds from the current position and opens them in your player")},
            {"ed.preset", ("Εξαγωγή με", "Export with")},
            {"ed.fast", ("Γρήγορο κόψιμο (χωρίς re-encode)", "Fast cut (no re-encode)")},
            {"ed.tip.fast", ("Μόνο κόψιμο/σίγαση: ακαριαίο, χωρίς απώλεια ποιότητας, αρχή στο κοντινότερο keyframe", "Cut/mute only: instant, lossless, start at the nearest keyframe")},
            {"ed.export", ("Εξαγωγή…", "Export…")},
            {"ed.exporting", ("Εξαγωγή…", "Exporting…")},
            {"ed.exported", ("Έτοιμο: {0}", "Done: {0}")},
            {"ed.preparingpreview", ("Προετοιμασία δοκιμής…", "Preparing test…")},
            {"ed.savingframe", ("Αποθήκευση καρέ…", "Saving frame…")},
            {"ed.makinggif", ("Δημιουργία GIF…", "Making GIF…")},
            {"ed.extracting", ("Εξαγωγή ήχου…", "Extracting audio…")},
            {"ed.saved", ("Αποθηκεύτηκε: {0}", "Saved: {0}")},
            {"err.unexpected", ("Συνέβη απρόσμενο σφάλμα. Οι λεπτομέρειες γράφτηκαν στο error.log στον φάκελο δεδομένων.", "An unexpected error occurred. Details were written to error.log in the data folder.")},
            {"err.noffmpeg", ("Δεν βρέθηκε το ffmpeg. Κατέβασέ το από Εργαλεία → Λήψη / ενημέρωση ffmpeg.", "ffmpeg was not found. Download it from Tools → Download / update ffmpeg.")},
            {"err.ffmpeg", ("Το ffmpeg σταμάτησε με σφάλμα:", "ffmpeg stopped with an error:")},
            {"err.noclips", ("Πρόσθεσε πρώτα τουλάχιστον ένα βίντεο.", "Add at least one video first.")},
            {"err.cliplength", ("Ένα κλιπ έχει μηδενική διάρκεια· έλεγξε αρχή και τέλος.", "A clip has zero length; check its start and end.")},
            {"err.copy.edits", ("Το γρήγορο κόψιμο δουλεύει μόνο για ένα κλιπ με κόψιμο, σίγαση ή υπότιτλους ως track. Για τις υπόλοιπες αλλαγές βγάλε το τικ.",
                                "Fast cut only works for a single clip with cut, mute or subtitle track. For other changes, untick it.")},
            {"err.speed.range", ("Η ταχύτητα πρέπει να είναι από 0.25× έως 4×.", "Speed must be between 0.25× and 4×.")},
            {"err.crop", ("Το crop βγαίνει έξω από την εικόνα ({0}×{1}) ή είναι πολύ μικρό.", "The crop goes outside the picture ({0}×{1}) or is too small.")},
            {"err.filemissing", ("Δεν βρέθηκε το αρχείο: {0}", "File not found: {0}")},
            {"err.sameasinput", ("Το αρχείο εξόδου δεν μπορεί να είναι ίδιο με ένα από τα αρχικά.", "The output file can't be one of the source files.")},
            {"err.noaudio", ("Το βίντεο δεν έχει ήχο.", "The video has no audio.")},
            {"err.noduration", ("δεν έχει διάρκεια (ίσως δεν είναι βίντεο)", "has no duration (maybe not a video)")},
            {"err.openfiles", ("Κάποια αρχεία δεν άνοιξαν:", "Some files could not be opened:")},
            {"err.outbeforein", ("Το τέλος πρέπει να είναι μετά την αρχή.", "The end must be after the start.")},
            {"err.badrange", ("Μη έγκυροι χρόνοι. Γράψε π.χ. 1:23.5 και το τέλος μετά την αρχή.", "Invalid times. Use e.g. 1:23.5, with the end after the start.")},
            {"err.outdir", ("Δεν μπορεί να δημιουργηθεί ο φάκελος εξόδου.", "The output folder can't be created.")},
            {"err.savepresets", ("Δεν αποθηκεύτηκαν τα presets.", "The presets could not be saved.")},
            {"err.preset.name", ("Δώσε όνομα στο preset.", "Give the preset a name.")},
            {"err.preset.exists", ("Υπάρχει ήδη preset με αυτό το όνομα.", "A preset with this name already exists.")},
            {"err.webm.video", ("Το WebM δέχεται μόνο VP9 ή AV1.", "WebM only accepts VP9 or AV1.")},
            {"err.webm.audio", ("Το WebM δέχεται μόνο ήχο Opus.", "WebM only accepts Opus audio.")},
            {"err.mp3", ("Το MP3 είναι μόνο ήχος με codec MP3 (βίντεο: «Χωρίς βίντεο»).", "MP3 is audio only with the MP3 codec (video: ""No video"").")},
            {"err.m4a", ("Το M4A είναι μόνο ήχος με codec AAC (βίντεο: «Χωρίς βίντεο»).", "M4A is audio only with the AAC codec (video: ""No video"").")},
            {"err.opus", ("Το .opus είναι μόνο ήχος με codec Opus.", ".opus is audio only with the Opus codec.")},
            {"err.flac", ("Το .flac είναι μόνο ήχος με codec FLAC.", ".flac is audio only with the FLAC codec.")},
            {"err.mov.vp9", ("Το MOV δεν δέχεται VP9.", "MOV does not accept VP9.")},
            {"err.mov.flac", ("Το MOV δεν δέχεται FLAC.", "MOV does not accept FLAC.")},
            {"err.container", ("Άγνωστος τύπος αρχείου.", "Unknown file type.")},
            {"err.nothing", ("Χωρίς βίντεο και χωρίς ήχο δεν μένει τίποτα για αποθήκευση.", "With no video and no audio there is nothing to save.")},
            {"err.vp9.hw", ("Το VP9 γίνεται μόνο με CPU.", "VP9 can only be encoded on the CPU.")},
            {"err.quality", ("Η ποιότητα πρέπει να είναι 0–51.", "Quality must be 0–51.")},
            {"err.speed", ("Η ταχύτητα encoder πρέπει να είναι 1–7.", "Encoder speed must be 1–7.")}
        }

    End Module

End Namespace

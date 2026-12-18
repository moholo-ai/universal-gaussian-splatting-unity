// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Moholo Inc.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Moholo.UniversalGaussianSplatting.Editor
{
    /// <summary>
    /// The look shared by the package's inspectors: the Moholo header, the one-line status, foldout groups that remember
    /// whether they are open (per user, EditorPrefs), sub-headings and property rows with their resolved Auto value.
    /// Everything is drawn with the editor's own styles and adapts to the light and the dark skin; nothing is fetched.
    /// </summary>
    public static class MoholoInspectorGUI
    {
        /// <summary>
        /// Where the groups' open state is kept (EditorPrefs, shared by every project of the user). Tests that open and
        /// close groups set their own prefix so that they never change what the user sees.
        /// </summary>
        public static string PrefsPrefix = "Moholo.UniversalGaussianSplatting.Inspector.";
        const string Wordmark = "MOHOLO";

        static bool Dark { get { return EditorGUIUtility.isProSkin; } }
        static Color HeaderBackground { get { return Dark ? new Color(0.105f, 0.105f, 0.115f) : new Color(0.86f, 0.86f, 0.875f); } }
        static Color HeaderInk { get { return Dark ? new Color(0.925f, 0.918f, 0.902f) : new Color(0.043f, 0.043f, 0.047f); } }
        static Color HeaderDim { get { return Dark ? new Color(0.62f, 0.62f, 0.65f) : new Color(0.32f, 0.32f, 0.35f); } }
        /// <summary>The brand accent (the site's #4dd5ff) and a deeper tone of it that reads on the light skin.</summary>
        public static Color Accent { get { return Dark ? new Color(0.302f, 0.835f, 1f) : new Color(0.02f, 0.47f, 0.66f); } }
        static Color Separator { get { return Dark ? new Color(0f, 0f, 0f, 0.45f) : new Color(0f, 0f, 0f, 0.18f); } }

        static GUIStyle s_letter, s_product, s_status, s_sub, s_note, s_warnNote;

        static GUIStyle Letter
        {
            get
            {
                if (s_letter == null)
                {
                    s_letter = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0), alignment = TextAnchor.MiddleLeft };
                }
                return s_letter;
            }
        }

        static GUIStyle Product
        {
            get
            {
                if (s_product == null) s_product = new GUIStyle(EditorStyles.label) { fontSize = 11, alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip, padding = new RectOffset(0, 0, 0, 0) };
                return s_product;
            }
        }

        static GUIStyle StatusText
        {
            get
            {
                if (s_status == null) s_status = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { fontSize = 10, richText = false, padding = new RectOffset(0, 0, 2, 2), alignment = TextAnchor.MiddleLeft };
                s_status.normal.textColor = EditorStyles.label.normal.textColor; // follows a skin switch
                return s_status;
            }
        }

        static GUIStyle SubStyle
        {
            get
            {
                if (s_sub == null) s_sub = new GUIStyle(EditorStyles.miniBoldLabel) { padding = new RectOffset(0, 0, 4, 0) };
                s_sub.normal.textColor = EditorStyles.label.normal.textColor;
                return s_sub;
            }
        }

        /// <summary>A small wrapped line under a setting (Auto values, notes): never wider than the inspector.</summary>
        public static GUIStyle Note
        {
            get
            {
                if (s_note == null) s_note = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
                s_note.normal.textColor = HeaderDim;
                return s_note;
            }
        }

        static GUIStyle WarnNote
        {
            get
            {
                if (s_warnNote == null) s_warnNote = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { fontStyle = FontStyle.Bold };
                s_warnNote.normal.textColor = Dark ? new Color(1f, 0.76f, 0.3f) : new Color(0.62f, 0.36f, 0f);
                return s_warnNote;
            }
        }

        // ------------------------------------------------------------------ header

        /// <summary>The Moholo wordmark (letter-spaced, bold, as on moholo.co) with the component's name on the right.</summary>
        public static void Header(string product)
        {
            Rect r = GUILayoutUtility.GetRect(1f, 34f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) { GUILayout.Space(4f); return; }
            EditorGUI.DrawRect(r, HeaderBackground);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1f, r.width, 1f), Separator);

            GUIStyle letter = Letter;
            Color keep = GUI.color;
            float tracking = Mathf.Round(letter.fontSize * 0.3f); // letter-spacing .3em, as the site's wordmark
            float textWidth = 0f;
            var sizes = new Vector2[Wordmark.Length];
            for (int i = 0; i < Wordmark.Length; i++) { sizes[i] = letter.CalcSize(new GUIContent(Wordmark[i].ToString())); textWidth += sizes[i].x + (i > 0 ? tracking : 0f); }
            float x = r.x + 10f, h = sizes[0].y, y = r.y + Mathf.Round((r.height - h) * 0.5f) - 1f;
            letter.normal.textColor = HeaderInk;
            for (int i = 0; i < Wordmark.Length; i++)
            {
                GUI.Label(new Rect(x, y, sizes[i].x + 1f, h), Wordmark[i].ToString(), letter);
                x += sizes[i].x + tracking;
            }
            // the accent: a short line under the wordmark
            EditorGUI.DrawRect(new Rect(r.x + 10f, y + h + 1f, 18f, 2f), Accent);

            float left = r.x + 10f + textWidth + 14f, right = r.xMax - 10f;
            if (!string.IsNullOrEmpty(product) && right - left > 40f)
            {
                Product.normal.textColor = HeaderDim;
                GUI.Label(new Rect(left, r.y, right - left, r.height - 1f), product, Product);
            }
            GUI.color = keep;
            GUILayout.Space(4f);
        }

        // ------------------------------------------------------------------ status

        public enum Tone { Neutral, Busy, Good, Bad }

        /// <summary>One wrapped line: a coloured dot for the state and the facts joined by middle dots.</summary>
        public static void Status(Tone tone, IList<string> parts, GUIContent trailingButton, System.Action onButton)
        {
            var text = new GUIContent(string.Join("  ·  ", parts));
            GUIStyle box = EditorStyles.helpBox;
            float buttonWidth = trailingButton != null ? 24f : 0f;
            float width = EditorGUIUtility.currentViewWidth - 40f; // the inspector's margins and scroll bar
            float textWidth = Mathf.Max(40f, width - 26f - buttonWidth);
            float height = Mathf.Max(22f, StatusText.CalcHeight(text, textWidth) + 6f);
            Rect r = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) box.Draw(r, false, false, false, false);
            Color dot;
            switch (tone)
            {
                case Tone.Good: dot = Dark ? new Color(0.36f, 0.82f, 0.45f) : new Color(0.1f, 0.6f, 0.22f); break;
                case Tone.Busy: dot = Dark ? new Color(1f, 0.76f, 0.3f) : new Color(0.85f, 0.55f, 0f); break;
                case Tone.Bad: dot = Dark ? new Color(1f, 0.42f, 0.4f) : new Color(0.8f, 0.12f, 0.1f); break;
                default: dot = HeaderDim; break;
            }
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(r.x + 8f, r.y + Mathf.Round(r.height * 0.5f) - 4f, 8f, 8f), EditorGUIUtility.whiteTexture, ScaleMode.StretchToFill, true, 0f, dot, 0f, 4f);
            Rect tr = new Rect(r.x + 22f, r.y + 3f, r.width - 26f - buttonWidth, r.height - 6f);
            GUI.Label(tr, text, StatusText);
            if (trailingButton != null && GUI.Button(new Rect(r.xMax - buttonWidth - 2f, r.y + Mathf.Round((r.height - 20f) * 0.5f), buttonWidth, 20f), trailingButton, EditorStyles.iconButton))
                if (onButton != null) onButton();
            GUILayout.Space(2f);
        }

        /// <summary>The editor's refresh icon with a tooltip (text when the icon is missing).</summary>
        public static GUIContent IconButton(string icon, string fallback, string tooltip)
        {
            GUIContent c = EditorGUIUtility.IconContent(icon);
            if (c == null || c.image == null) return new GUIContent(fallback, tooltip);
            return new GUIContent(c.image, tooltip);
        }

        // ------------------------------------------------------------------ groups

        /// <summary>Group headers drawn so far (repaints only); read by the inspector screenshot tests.</summary>
        public static int GroupsDrawn;

        /// <summary>Starts a foldout group whose open state is kept per user. Always pair with <see cref="EndGroup"/>.</summary>
        public static bool BeginGroup(string key, string title, string tooltip, bool openByDefault)
        {
            if (Event.current != null && Event.current.type == EventType.Repaint) GroupsDrawn++;
            string pref = PrefsPrefix + key;
            bool open = EditorPrefs.GetBool(pref, openByDefault);
            GUILayout.Space(2f);
            bool now = EditorGUILayout.BeginFoldoutHeaderGroup(open, new GUIContent(title, tooltip));
            if (now != open) EditorPrefs.SetBool(pref, now);
            if (now) { EditorGUI.indentLevel++; GUILayout.Space(1f); }
            return now;
        }

        public static void EndGroup(bool open)
        {
            if (open) { EditorGUI.indentLevel--; GUILayout.Space(4f); }
            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        /// <summary>A small bold heading inside a group.</summary>
        public static void SubHeading(string title, string tooltip = null)
        {
            EditorGUILayout.LabelField(new GUIContent(title, tooltip), SubStyle);
        }

        /// <summary>A grey wrapped note at the current indent.</summary>
        public static void NoteLine(string text, string tooltip = null)
        {
            EditorGUILayout.LabelField(new GUIContent(text, tooltip), Note);
        }

        /// <summary>An amber wrapped note at the current indent (a setting that changes the picture is on).</summary>
        public static void WarnLine(string text)
        {
            EditorGUILayout.LabelField(new GUIContent(text), WarnNote);
        }

        /// <summary>A read-only "label   value" row, the value wrapped when long.</summary>
        public static void InfoRow(string label, string value, string tooltip = null)
        {
            EditorGUILayout.LabelField(new GUIContent(label, tooltip), new GUIContent(value, tooltip), EditorStyles.wordWrappedLabel);
        }

        // ------------------------------------------------------------------ properties

        /// <summary>Display names where the nicified field name reads badly (abbreviations, units).</summary>
        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            { "source", "File or URL" },
            { "maxShDegree", "Max SH Degree" },
            { "shBandTolerance", "SH Tolerance" },
            { "flipY", "Flip Y" },
            { "maxExtentSigma", "Max Extent" },
            { "sortBits", "Sort Depth Bits" },
            { "viewPassMinGaussians", "View Pass From" },
            { "clusterMinGaussians", "Clusters From" },
            { "slicedSortBudgetMs", "Sliced Sort Budget" },
            { "loadEffectSeconds", "Effect Duration" },
            { "target", "Blend Target" },
            { "maxGaussians", "Max Gaussians" },
            { "readAhead", "Read Ahead" },
            { "webDirectUpload", "Direct Order Upload" },
            { "debugMode", "Shader Debug Mode" },
        };

        public static GUIContent LabelOf(SerializedProperty p)
        {
            string name;
            return new GUIContent(Labels.TryGetValue(p.name, out name) ? name : p.displayName, p.tooltip);
        }

        /// <summary>
        /// A property with its display name and tooltip and, when it is on Auto, what Auto resolves to for the active build
        /// target on a wrapped grey line under it (the line's tooltip names where the value comes from).
        /// </summary>
        public static void Field(SerializedObject so, string name, BuildTarget buildTarget)
        {
            SerializedProperty p = so.FindProperty(name);
            if (p == null) return;
            EditorGUILayout.PropertyField(p, LabelOf(p), true);
            string auto = SplatPlatformOptions.AutoLabel(p, buildTarget);
            if (auto != null)
            {
                string source;
                using (new EditorGUI.IndentLevelScope(1))
                    NoteLine(auto, SplatPlatformDefaults.Sources.TryGetValue(p.name, out source) ? source : null);
            }
        }
    }
}

using Playnite.Common;
using Playnite.Plugins;
using Playnite.SDK;
using Playnite.SDK.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Playnite
{
    public class ControlTemplateTools
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        private sealed class PluginControlDescriptor
        {
            public PluginUiElementSupport Support { get; }
            public string ElementName { get; }
            public string FullName { get; }

            public PluginControlDescriptor(PluginUiElementSupport support, string elementName, string fullName)
            {
                Support = support;
                ElementName = elementName;
                FullName = fullName;
            }
        }

        private sealed class ExtensionCountHolder
        {
            public int CustomElementCount;
        }

        private static readonly object cacheLock = new object();
        private static readonly ConditionalWeakTable<ExtensionFactory, ConditionalWeakTable<ControlTemplate, PluginControlDescriptor[]>> templateCache =
            new ConditionalWeakTable<ExtensionFactory, ConditionalWeakTable<ControlTemplate, PluginControlDescriptor[]>>();
        private static readonly ConditionalWeakTable<ExtensionFactory, ExtensionCountHolder> extensionCountCache =
            new ConditionalWeakTable<ExtensionFactory, ExtensionCountHolder>();

        public static void InitializePluginControls(
            ExtensionFactory extensions,
            ControlTemplate template,
            FrameworkElement templateParent,
            ApplicationMode mode,
            object contextSource,
            string contextPath)
        {
            if (DesignerTools.IsInDesignMode || extensions == null || template == null || templateParent == null)
            {
                return;
            }

            var customElements = extensions.CustomElementList;
            if (customElements == null || customElements.Count == 0)
            {
                return;
            }

            PluginControlDescriptor[] descriptors;
            lock (cacheLock)
            {
                var countHolder = extensionCountCache.GetOrCreateValue(extensions);
                if (!templateCache.TryGetValue(extensions, out var byTemplate) || countHolder.CustomElementCount != customElements.Count)
                {
                    byTemplate = new ConditionalWeakTable<ControlTemplate, PluginControlDescriptor[]>();
                    templateCache.Remove(extensions);
                    templateCache.Add(extensions, byTemplate);
                    countHolder.CustomElementCount = customElements.Count;
                }

                if (!byTemplate.TryGetValue(template, out descriptors))
                {
                    var discovered = new List<PluginControlDescriptor>();
                    foreach (var p in customElements)
                    {
                        if (p?.ElementList == null)
                        {
                            continue;
                        }

                        foreach (var elemName in p.ElementList)
                        {
                            var fullName = $"{p.SourceName}_{elemName}";
                            if (template.FindName(fullName, templateParent) is ContentControl)
                            {
                                discovered.Add(new PluginControlDescriptor(p, elemName, fullName));
                            }
                        }
                    }

                    descriptors = discovered.ToArray();
                    byTemplate.Add(template, descriptors);
                }
            }

            for (int i = 0; i < descriptors.Length; i++)
            {
                var desc = descriptors[i];
                if (template.FindName(desc.FullName, templateParent) is ContentControl elem)
                {
                    Control plugControl = null;
                    try
                    {
                        plugControl = desc.Support.Source.GetGameViewControl(new SDK.Plugins.GetGameViewControlArgs
                        {
                            Name = desc.ElementName,
                            Mode = mode
                        });
                    }
                    catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                    {
                        logger.Error(e, $"Failed to get plugin control: {desc.Support.Source}.");
                    }

                    if (plugControl == null)
                    {
                        continue;
                    }

                    if (contextSource == null)
                    {
                        BindingTools.SetBinding(plugControl,
                            plugControl is PluginUserControl ? PluginUserControl.GameContextProperty : Control.DataContextProperty,
                            contextPath);
                    }
                    else
                    {
                        BindingTools.SetBinding(plugControl,
                            plugControl is PluginUserControl ? PluginUserControl.GameContextProperty : Control.DataContextProperty,
                            contextSource,
                            contextPath);
                    }

                    elem.Focusable = false;
                    elem.Content = plugControl;
                }
            }
        }
    }
}

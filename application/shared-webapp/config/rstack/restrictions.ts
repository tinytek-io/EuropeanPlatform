// Imports and properties that must not be used directly, each with the way to do it instead.

const historyMessage =
  "Never manipulate window.history directly; the single router owns history. Navigate with useNavigate() or <Link>.";

export const restrictedProperties = [
  { property: "pushState", message: historyMessage },
  { property: "replaceState", message: historyMessage }
];

export const restrictedImports = {
  paths: [
    { name: "clsx", message: "Use cn() from @repo/ui/utils instead." },
    {
      name: "recharts",
      message:
        "Import chart components from @repo/ui/components/Chart instead. The shared wrappers default accessibilityLayer={true} on chart types so Tab routes to data points and the focus ring matches our theme — importing recharts directly bypasses this and Chrome will paint its native blue focus ring on the SVG."
    },
    {
      name: "@tanstack/react-router",
      importNames: ["createRouter"],
      message:
        "Only shared/lib/router/router.tsx may create a router. Exactly one router owns history and rendering per page; federated modules contribute route subtrees to the host router and must never mount a router of their own."
    },
    {
      name: "react-dom",
      importNames: ["createPortal"],
      message:
        "Do not portal into shared DOM nodes. Render into a container owned by a single component (e.g. BannerContainer children) so every DOM region has exactly one writer."
    }
  ]
};

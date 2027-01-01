import { define } from "rstack";

import { formatConfig } from "./shared-webapp/config/rstack/format.ts";
import { lintConfig } from "./shared-webapp/config/rstack/lint.ts";

// Linting and formatting are configured here for every package; builds and tests are configured per package.
define.lint(lintConfig);
define.fmt(formatConfig);

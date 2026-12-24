// Checks the admin panel against the test server from dev/test-server.sh, like browser-check.mjs. Run one scenario at a time:
//   podman run --rm --pod hopparr-plugin-test --security-opt label=disable -v "$PWD/dev/.run/node:/n" -v "$PWD/dev:/d" \
//     mcr.microsoft.com/playwright:v1.66.1-noble node /d/panel-check.mjs desktopEnglish
// desktopEnglish, phoneHungarian, requests, longRequests, movieHeader, manualImport, backAndForward, movies, longMovies and moviesPhone each need a
// freshly started stub, like all scenarios of panel-series.mjs; containerDown needs it stopped.
import { finish } from './browser.mjs';
import { movieScenarios } from './panel-movies.mjs';
import { overallScenarios } from './panel-overall.mjs';
import { reportScenarios } from './panel-reports.mjs';
import { requestScenarios } from './panel-requests.mjs';
import { searchScenarios } from './panel-search.mjs';
import { seriesScenarios } from './panel-series.mjs';
import { settingsScenarios } from './panel-settings.mjs';

const scenarios = { ...overallScenarios, ...requestScenarios, ...searchScenarios, ...movieScenarios, ...seriesScenarios, ...reportScenarios, ...settingsScenarios };
await scenarios[process.argv[2]]();
await finish();

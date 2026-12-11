import { sleep } from 'k6';
import http from 'k6/http';
import { Rate, Trend } from 'k6/metrics';
import { apiUrl, getRandomUser, login, executeUserJourney } from './common.js';

const errorRate = __ENV.ERROR_RATE ? parseFloat(__ENV.ERROR_RATE) : 0.0;
const useGitHubMock = __ENV.LAB8_GITHUB_MOCK === '1';
const releaseRequest = 'GET /integrations/github/latest-release';
const releaseValid = useGitHubMock ? new Rate('github_release_valid') : null;
const releaseDuration = useGitHubMock ? new Trend('github_release_duration', true) : null;

export const options = {
    scenarios: {
        soak_test: {
            executor: 'constant-vus',
            vus: useGitHubMock ? Number(__ENV.LAB8_VUS || '500') : 100,
            duration: useGitHubMock ? (__ENV.LAB8_DURATION || '10m') : '10m',
        },
    },
};

if (useGitHubMock) {
    options.thresholds = {
        http_req_failed: ['rate==0'],
        github_release_valid: ['rate==1'],
        [`http_reqs{name:${releaseRequest}}`]: ['count>0'],
    };
}

function requestMockRelease(token) {
    const response = http.get(`${apiUrl}/api/v2/integrations/github/repos/cli/cli/latest-release`, {
        headers: { Authorization: `Bearer ${token}` },
        tags: { name: releaseRequest },
    });

    releaseDuration.add(response.timings.duration);
    let valid = false;
    if (response.status === 200) {
        try {
            valid = response.json('tagName') === 'v0.0.0-lab8';
        } catch (error) {
            console.error(`Invalid release response: ${error}`);
        }
    }
    releaseValid.add(valid);
}

export default function () {
    const user = getRandomUser();
    let token = null;

    try {
        token = login(user);
    } catch (e) {
        sleep(1.0);
        return;
    }

    if (!token) {
        sleep(1.0);
        return;
    }

    for (let i = 0; i < 3; i++) {
        executeUserJourney(token, errorRate);
    }

    if (useGitHubMock) {
        requestMockRelease(token);
    }
}

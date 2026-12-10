import { sleep } from 'k6';
import { getRandomUser, login, executeUserJourney } from './common.js';

export const options = {
    scenarios: {
        ramp_up_test: {
            executor: 'ramping-vus',
            startVUs: 2,
            stages: [
                // { duration: '30s', target: 15 },
                // { duration: '30s', target: 40 },
                // { duration: '30s', target: 80 },
                // { duration: '30s', target: 120 },
                // { duration: '15s', target: 0 },

                { duration: '20s', target: 10 },
                { duration: '20s', target: 25 },
                { duration: '20s', target: 50 },
                { duration: '20s', target: 100 },
                // { duration: '1m', target: 250 },
                // { duration: '1m', target: 500 },
                { duration: '15s', target: 0 },
            ],
        },
    },
    thresholds: {
        http_req_failed: ['rate<0.05'],
    },
};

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
        executeUserJourney(token, 0.0);
    }
}

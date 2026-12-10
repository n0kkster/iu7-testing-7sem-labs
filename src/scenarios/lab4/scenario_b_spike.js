import { sleep } from 'k6';
import { getRandomUser, login, executeUserJourney } from './common.js';

export const options = {
    scenarios: {
        spike_test: {
            executor: 'ramping-vus',
            startVUs: 2,
            stages: [
                { duration: '10s', target: 15 },
                { duration: '10s', target: 30 },
                { duration: '10s', target: 100 },
                { duration: '290s', target: 100 },
                { duration: '1s', target: 150 },
                { duration: '9s', target: 150 },
                { duration: '10s', target: 100 },
                { duration: '290s', target: 100 },
                { duration: '10s', target: 0 },
            ],
        },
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

// Isolated browser fixtures. Production statistics come exclusively from MarketAnalyticsService.
import { getScope, statistics, directions } from '../../src/data.js';
export function marketFixture(params) {
  const direction = params.get('direction') || 'analyst';
  const region = params.get('region') || 'all';
  const regionNames = { 'hh:1': 'Москва', 'hh:2': 'Санкт-Петербург', 'hh:3': 'Екатеринбург', 'hh:22': 'Владивосток' };
  const jobs = getScope({ direction, level: params.get('level') || 'all', regions: ['all', 'hh:113'].includes(region) ? [] : [regionNames[region] || region] });
  const ranking = statistics(jobs, directions[direction].skills, params.get('type') || 'all', params.get('q') || '');
  return { direction, source: 'vacancy-service', catalogVersion: 1, snapshotId: 'test-current', snapshotDate: '2026-10-20T00:00:00Z',
    previousSnapshotDate: '2026-10-15T00:00:00Z', updateIntervalDays: 5, total: jobs.length, excludedVacancies: 0, unspecifiedLevelCount: 0,
    regions: ['Москва', 'Удалённая работа', 'Владивосток'], ranking,
    trends: [10, 15, 20].map((day, index) => ({ snapshotId: `test-${day}`, date: `2026-10-${day}T00:00:00Z`,
      values: ranking.slice(0, 2).map(item => ({ skill: item.skill, category: item.category, count: Math.max(0, item.count - (2 - index) * 3) })) })) };
}

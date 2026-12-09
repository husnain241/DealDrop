import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, LOCALE_ID } from '@angular/core';
import { moneyLabel, trendHeights } from './analytics-display';
import { AnalyticsTrend } from './analytics-models';

@Component({
  selector: 'app-analytics-trend',
  imports: [DatePipe],
  styleUrls: ['../deals/deal-ui.scss', './analytics-trend-chart.scss'],
  template: `
    <figure class="panel chart">
      <figcaption>
        {{ title() }}
        @if (currency()) {
          <small>({{ currency() }})</small>
        }
      </figcaption>
      @if (currency() || field() === 'reservations') {
        <p class="chart-dates">Peak {{ peak() }}</p>
        <div class="plot" [class.revenue]="field() === 'revenue'" aria-hidden="true">
          @for (row of rows(); track row.startsAt) {
            <span [style.height.%]="row.height"></span>
          }
        </div>
        <div class="chart-dates" aria-hidden="true">
          <span>{{ rows()[0]?.startsAt | date: 'MMM d' : 'UTC' }}</span>
          <span>{{ rows().at(-1)?.startsAt | date: 'MMM d' : 'UTC' }}</span>
        </div>
        <details>
          <summary>View {{ title().toLowerCase() }} data</summary>
          <div
            class="table-region data"
            role="region"
            [attr.aria-label]="title() + ' data'"
            tabindex="0"
          >
            <table [attr.aria-label]="title() + ' by UTC bucket'">
              <thead>
                <tr>
                  <th scope="col">Bucket start (UTC)</th>
                  <th scope="col">{{ valueLabel() }}</th>
                </tr>
              </thead>
              <tbody>
                @for (row of rows(); track row.startsAt) {
                  <tr>
                    <th scope="row">{{ row.startsAt | date: 'mediumDate' : 'UTC' }}</th>
                    <td>{{ row.label }}</td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        </details>
      } @else {
        <p>No confirmed revenue in this period.</p>
      }
    </figure>
  `,
})
export class AnalyticsTrendChart {
  readonly title = input.required<string>();
  readonly field = input.required<'revenue' | 'reservations'>();
  readonly currency = input<string | null>(null);
  readonly points = input.required<AnalyticsTrend[]>();
  private readonly locale = inject(LOCALE_ID);
  protected readonly valueLabel = computed(() => this.currency() ?? 'Reservations');
  protected readonly peak = computed(
    () => this.rows().find((row) => row.height === 100)?.label ?? this.rows()[0]?.label,
  );
  protected readonly rows = computed(() => {
    const currency = this.currency();
    const values = this.points().map((point) => point[this.field()]);
    const heights = trendHeights(values);
    return this.points().map((point, index) => ({
      startsAt: point.startsAt,
      height: heights[index],
      label:
        currency && point.revenue !== null
          ? moneyLabel(point.revenue, currency, this.locale)
          : point.reservations.toLocaleString(this.locale),
    }));
  });
}

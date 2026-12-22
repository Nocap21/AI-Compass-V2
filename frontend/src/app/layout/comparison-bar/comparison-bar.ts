import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ToolComparisonService } from '../../services/tool-comparison.service';

@Component({
  imports: [RouterLink],
  selector: 'app-comparison-bar',
  styleUrl: './comparison-bar.scss',
  templateUrl: './comparison-bar.html',
})
export class ComparisonBar {
  readonly comparison = inject(ToolComparisonService);
}
